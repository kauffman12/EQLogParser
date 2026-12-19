using System.Text;

#nullable enable annotations

namespace EQLogParser;

internal enum RaidDeathEventType { Damage, Healing, Spell }

internal readonly record struct RaidDeathActivity(double Time, RaidDeathEventType Type, string? Source, string? Detail, long? Amount);

/// <summary>A captured death and its timestamp-ordered activity.</summary>
internal sealed record RaidReportDeath(double Time, string Name, string? Killer, string? Message,
  IReadOnlyList<RaidDeathActivity> Activity);

/// <summary>Specials and death context frozen once for the shared report, never read during board builds.</summary>
internal sealed record RaidReportAnnotations(IReadOnlyDictionary<string, string> Specials, IReadOnlyList<RaidReportDeath> Deaths)
{
  internal const int DeathLookback = 20;
  internal static readonly RaidReportAnnotations Empty = new(new Dictionary<string, string>(), []);

  internal static RaidReportAnnotations Capture(TimeRange ranges, Func<string, double, bool> isPlayer, CancellationToken stop)
  {
    var codes = new Dictionary<string, StringBuilder>(StringComparer.OrdinalIgnoreCase);
    var deaths = new List<RaidReportDeath>();
    var seenSpecials = new HashSet<SpecialRecord>();
    var seenDeaths = new HashSet<DeathRecord>();
    foreach (var segment in ranges.TimeSegments)
    {
      stop.ThrowIfCancellationRequested();
      // Match the desktop windows and code order, without re-reading overlapping occurrences on every board.
      foreach (var (_, special) in RecordsStore.Instance.GetSpecialsDuring(segment.BeginTime - StatsUtil.SpecialOffset, segment.EndTime))
      {
        stop.ThrowIfCancellationRequested();
        if (seenSpecials.Add(special)) Append(special.Player, special.Code);
      }
      foreach (var (time, death) in RecordsStore.Instance.GetDeathsDuring(segment.BeginTime, segment.EndTime + StatsUtil.DeathOffset))
      {
        stop.ThrowIfCancellationRequested();
        if (!seenDeaths.Add(death) || string.IsNullOrEmpty(death.Killed) || !isPlayer(death.Killed, time)) continue;
        Append(death.Killed, "X");
        deaths.Add(new RaidReportDeath(time, death.Killed, death.Killer, death.Message, []));
      }
    }

    return new RaidReportAnnotations(codes.ToDictionary(pair => pair.Key, pair => pair.Value.ToString(),
      StringComparer.OrdinalIgnoreCase), deaths);

    void Append(string? name, string? code)
    {
      if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(code)) return;
      if (!codes.TryGetValue(name, out var text)) codes[name] = text = new StringBuilder();
      text.Append(code);
    }
  }

  internal RaidReportAnnotations WithContext(SummaryInput input, HealFactTable? heals, int healCount,
    IReadOnlyList<ReportSpellEvent> spells, CancellationToken stop)
  {
    if (Deaths.Count == 0) return this;
    var deaths = Deaths;
    var windows = new TimeRange();
    var targets = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
    var activity = new List<RaidDeathActivity>[deaths.Count];
    for (var i = 0; i < deaths.Count; i++)
    {
      var death = deaths[i];
      // Strict union of ordered windows; TimeRange.Add would fill the short gaps between deaths.
      var begin = death.Time - DeathLookback;
      if (windows.TimeSegments.Count > 0 && windows.TimeSegments[^1].EndTime >= begin)
        windows.TimeSegments[^1].EndTime = death.Time;
      else
        windows.TimeSegments.Add(new TimeSegment(begin, death.Time));
      if (!targets.TryGetValue(death.Name, out var indexes)) targets[death.Name] = indexes = [];
      indexes.Add(i);
      activity[i] = [];
    }

    foreach (var fight in input.Fights)
    {
      foreach (var block in fight.TankingBlocks)
      {
        stop.ThrowIfCancellationRequested();
        if (!windows.Contains(block.BeginTime)) continue;
        foreach (var action in block.Actions)
        {
          if (action is DamageRecord { Total: > 0 } hit)
            Add(hit.Defender, new RaidDeathActivity(block.BeginTime, RaidDeathEventType.Damage, hit.Attacker, hit.SubType, hit.Total));
        }
      }
    }

    var context = heals is null ? input.Heals ?? [] : HealSummarySource.Materialize(heals, windows, healCount, stop);
    foreach (var (time, heal) in context)
    {
      stop.ThrowIfCancellationRequested();
      if (heal.Total > 0 && windows.Contains(time))
        Add(heal.Healed, new RaidDeathActivity(time, RaidDeathEventType.Healing, heal.Healer, heal.SubType, heal.Total));
    }

    // The report's padded spell window covers the full death lookback and tail. Never re-open the live store here.
    foreach (var spell in spells)
    {
      stop.ThrowIfCancellationRequested();
      if (!spell.Received || string.IsNullOrEmpty(spell.Actor) || !targets.ContainsKey(spell.Actor)) continue;
      var detail = spell.Data?.NameAbbrv;
      if (spell.Candidates is { Count: > 0 } candidates)
      {
        var data = candidates[0];
        detail = string.IsNullOrEmpty(data.LandsOnOther) ? data.LandsOnYou : data.LandsOnOther;
      }
      if (!string.IsNullOrEmpty(detail))
        Add(spell.Actor, new RaidDeathActivity(spell.Time, RaidDeathEventType.Spell, null, detail, null));
    }

    return this with
    {
      Deaths = [.. deaths.Select((death, index) => death with { Activity = [.. activity[index].OrderBy(entry => entry.Time)] })]
    };

    void Add(string? target, RaidDeathActivity entry)
    {
      if (target is null || !targets.TryGetValue(target, out var indexes)) return;
      var lo = 0;
      var hi = indexes.Count;
      while (lo < hi)
      {
        var mid = lo + (hi - lo) / 2;
        if (deaths[indexes[mid]].Time < entry.Time) lo = mid + 1;
        else hi = mid;
      }
      for (var i = lo; i < indexes.Count && deaths[indexes[i]].Time - DeathLookback <= entry.Time; i++)
        activity[indexes[i]].Add(entry);
    }
  }
}
