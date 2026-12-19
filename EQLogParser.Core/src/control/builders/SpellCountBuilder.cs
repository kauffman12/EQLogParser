using System.Runtime.InteropServices;

namespace EQLogParser
{
  internal static class SpellCountBuilder
  {
    public const double BuffOffset = 30d;
    public const double HalfOffset = BuffOffset / 2;
    public const double DmgOffset = 5d;

    internal static SpellCountData GetSpellCounts(List<string> playerList, PlayerStats raidStats)
    {
      var result = new SpellCountData();
      var castsDuring = new HashSet<IAction>();
      var receivedDuring = new HashSet<IAction>();
      QuerySpells(raidStats, castsDuring, receivedDuring);

      // membership is tested once per cast/received action: a hash set keeps that O(1) where
      // List.Contains was O(n). Ordinal matches the exact semantics of List<string>.Contains.
      var playerLookup = playerList is not null
        ? new HashSet<string>(playerList, StringComparer.Ordinal)
        : null;

      foreach (var action in castsDuring)
      {
        if (action is SpellCast { SpellData: not null } cast)
        {
          if ((playerLookup is not null && playerLookup.Contains(cast.Caster)) || (playerLookup is null && IdentityLookup.IsOneOfUs(cast.Caster))) // seam: roster, then this capture, then memory
          {
            UpdateMaps(cast.SpellData, cast.Caster, result.PlayerCastCounts, result.PlayerInterruptedCounts, result.MaxCastCounts,
              result.UniqueSpells, cast.Interrupted);
            result.UniquePlayers[cast.Caster] = true;
          }
        }
      }

      foreach (var action in receivedDuring)
      {
        // don't include detrimental received spells since they're mostly things like being nuked
        if (action is ReceivedSpell { SpellData: not null, IsWearOff: false } received)
        {
          if ((playerLookup is not null && playerLookup.Contains(received.Receiver)) || (playerLookup is null && IdentityLookup.IsOneOfUs(received.Receiver))) // seam, same question as the cast loop
          {
            UpdateMaps(received.SpellData, received.Receiver, result.PlayerReceivedCounts, null, result.MaxReceivedCounts, result.UniqueSpells);
            result.UniquePlayers[received.Receiver] = true;
          }
        }
      }

      return result;
    }

    public static double QuerySpells(PlayerStats raidStats, HashSet<IAction> castsDuring,
      HashSet<IAction> receivedDuring, Dictionary<IAction, double> times = null)
      => WalkSpells(raidStats,
        // The candidate callback keeps its old placement: every spell READ inside a window got its time recorded,
        // including ones the min/max clip and the damaging-spell test then refused.
        times is null ? null : (beginTime, spell) => times[spell] = beginTime,
        (beginTime, spell) =>
        {
          if (spell is ReceivedSpell)
          {
            receivedDuring.Add(spell);
          }
          else
          {
            castsDuring.Add(spell);
          }
        });

    /// <summary>Count the clicked NPC's named casts and received spells within that life, without encounter padding.</summary>
    internal static (SpellCountData Counts, double Begin, double End) GetNpcFightCounts(DerivedFight fight)
    {
      var begin = fight.BeginTime;
      var end = double.IsFinite(fight.DeathTime) ? fight.DeathTime : fight.LastTime;
      var counts = new SpellCountData();
      RecordsStore.Instance.VisitSpellSnapshot([new TimeSegment(begin, end)], (_, action) =>
      {
        switch (action)
        {
          case SpellCast { SpellData: { } spell } cast when IsNpc(cast.Caster):
            UpdateMaps(spell, fight.Name, counts.PlayerCastCounts, counts.PlayerInterruptedCounts, counts.MaxCastCounts,
              counts.UniqueSpells, cast.Interrupted);
            counts.UniquePlayers[fight.Name] = true;
            break;
          case ReceivedSpell { IsWearOff: false } received when IsNpc(received.Receiver):
            // Resolve ambiguous messages as for a recipient with no class, without changing the shared record.
            var data = received.HasAmbiguity ? EQDataStore.ResolveSpellCandidates(received.Ambiguity, null) : received.SpellData;
            if (data is not null)
            {
              UpdateMaps(data, fight.Name, counts.PlayerReceivedCounts, null, counts.MaxReceivedCounts, counts.UniqueSpells);
              counts.UniquePlayers[fight.Name] = true;
            }
            break;
        }
      });
      return (counts, begin, end);

      bool IsNpc(string name) => string.Equals(fight.Name, name, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool PassesFrequency(SpellCountData counts, string spellId, string player, bool received,
      int minimum, bool includeInterruptedOnly)
    {
      var maximums = received ? counts.MaxReceivedCounts : counts.MaxCastCounts;
      if (maximums.GetValueOrDefault(spellId) > minimum) return true;
      // Any Frequency includes interrupted attempts for NPCs without changing the completed-cast count.
      return includeInterruptedOnly && !received && minimum == 0
        && counts.PlayerInterruptedCounts.TryGetValue(player, out var interrupted)
        && interrupted.GetValueOrDefault(counts.UniqueSpells[spellId].NameAbbrv) > 0;
    }

    /// <summary>Copy each occurrence once, without taking a live cast or landing out of the store.</summary>
    internal static List<ReportSpellEvent> CaptureReportSpells(TimeRange scope, CancellationToken stop)
    {
      var events = new List<ReportSpellEvent>();
      RecordsStore.Instance.VisitSpellSnapshot(SpellWindows(scope, BuffOffset, HalfOffset), (time, action) =>
      {
        stop.ThrowIfCancellationRequested();
        if (action is SpellCast { SpellData: { } data } cast)
        {
          events.Add(new ReportSpellEvent(time, cast.Caster, data, null, false, cast.Interrupted));
        }
        else if (action is ReceivedSpell { IsWearOff: false } landing && (landing.HasAmbiguity || landing.SpellData is not null))
        {
          // Only query fallbacks leave candidates attached. A parser cast match arrives with one resolved spell.
          events.Add(new ReportSpellEvent(time, landing.Receiver, landing.HasAmbiguity ? null : landing.SpellData,
            landing.HasAmbiguity ? landing.Ambiguity.ToArray() : null, true, false));
        }
      });

      return events;
    }

    internal static void WalkReportSpells(TimeRange scope, IReadOnlyList<ReportSpellEvent> events,
      Func<string, double, string> classAt, Action<ReportSpellEvent, SpellData> accept, CancellationToken stop)
    {
      if (scope.TimeSegments.Count == 0) return;
      var damageWindows = SpellWindows(scope, DmgOffset, 0);
      var endTime = scope.TimeSegments[^1].EndTime;
      var window = 0;
      foreach (var spell in events)
      {
        stop.ThrowIfCancellationRequested();
        var data = spell.Data ?? EQDataStore.ResolveSpellCandidates(spell.Candidates, classAt(spell.Actor, endTime));
        if (data is null) continue;
        while (window < damageWindows.Count && spell.Time > damageWindows[window].EndTime) window++;
        if (data.Damaging < 1 || (window < damageWindows.Count && spell.Time >= damageWindows[window].BeginTime))
          accept(spell, data);
      }
    }

    // Strict interval union: TimeRange.Add also joins near misses, which would admit damage in the holes.
    private static List<TimeSegment> SpellWindows(TimeRange scope, double lead, double tail)
    {
      var result = new List<TimeSegment>();
      foreach (var segment in scope.TimeSegments)
      {
        var from = segment.BeginTime - lead;
        var to = segment.EndTime + tail;
        if (result.Count > 0 && from <= result[^1].EndTime)
          result[^1].EndTime = Math.Max(result[^1].EndTime, to);
        else
          result.Add(new TimeSegment(from, to));
      }
      return result;
    }

    private static double WalkSpells(PlayerStats raidStats,
      Action<double, IAction> candidate, Action<double, IAction> accept)
    {
      var maxTime = raidStats.MaxBeginTime;
      var minTime = raidStats.MinBeginTime;
      var startTime = double.NaN;
      var timeSegments = CollectionsMarshal.AsSpan(raidStats.AllRanges.TimeSegments);
      var endTime = timeSegments.Length > 0 ? timeSegments[^1].EndTime : 0d;
      foreach (var segment in timeSegments)
      {
        var damageAfter = segment.BeginTime - DmgOffset;
        var damageBefore = segment.EndTime;

        foreach (var (beginTime, spell) in RecordsStore.Instance.GetSpellsDuring(segment.BeginTime - BuffOffset, segment.EndTime + HalfOffset))
        {
          candidate?.Invoke(beginTime, spell);

          var result = AddSpell(spell, beginTime, endTime, minTime, maxTime, accept, damageAfter, damageBefore);

          if (!double.IsNaN(result))
          {
            if (double.IsNaN(startTime) || result < startTime)
            {
              startTime = result;
            }
          }
        }
      }

      return startTime;
    }

    private static double AddSpell(IAction action, double beginTime, double endTime, double minTime, double maxTime,
      Action<double, IAction> accept, double damageAfter, double damageBefore)
    {
      if ((!double.IsNaN(minTime) && beginTime < minTime) || (!double.IsNaN(maxTime) && beginTime > maxTime))
      {
        return double.NaN;
      }

      if (action is SpellCast cast)
      {
        Add(beginTime, cast.SpellData, cast);
      }
      else if (action is ReceivedSpell { IsWearOff: false } received)
      {
        if (received.SpellData == null && received.Ambiguity.Count > 0 &&
            EQDataStore.ResolveSpellAmbiguity(received, endTime, out var replaced))
        {
          received.SpellData = replaced;
        }

        if (received.SpellData is not null)
        {
          Add(beginTime, received.SpellData, received);
        }
      }

      return beginTime;

      void Add(double theTime, SpellData spellData, IAction theAction)
      {
        if ((theTime >= damageAfter && theTime <= damageBefore) || spellData == null || spellData.Damaging < 1)
        {
          accept(theTime, theAction);
        }
      }
    }

    private static void UpdateMaps(SpellData theSpell, string thePlayer, Dictionary<string, Dictionary<string, uint>> playerCounts,
      Dictionary<string, Dictionary<string, uint>> interruptedCounts, Dictionary<string, uint> maxSpellCounts,
      Dictionary<string, SpellData> spellMap, bool interrupted = false)
    {
      if (!playerCounts.TryGetValue(thePlayer, out var counts))
      {
        counts = [];
        playerCounts[thePlayer] = counts;
      }

      counts.TryAdd(theSpell.Id, 0);
      counts[theSpell.Id] += interrupted ? 0u : 1;

      if (interruptedCounts is not null)
      {
        if (!interruptedCounts.TryGetValue(thePlayer, out var interrupts))
        {
          interrupts = [];
          interruptedCounts[thePlayer] = interrupts;
        }

        interrupts.TryAdd(theSpell.NameAbbrv, 0);
        interrupts[theSpell.NameAbbrv] += interrupted ? 1u : 0;
      }

      if (!maxSpellCounts.TryGetValue(theSpell.Id, out var maxCounts))
      {
        maxSpellCounts[theSpell.Id] = counts[theSpell.Id];
      }
      else if (counts[theSpell.Id] > maxCounts)
      {
        maxSpellCounts[theSpell.Id] = counts[theSpell.Id];
      }

      spellMap[theSpell.Id] = theSpell;
    }
  }
}
