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

  internal static RaidReportAnnotations Capture(SummaryInput input, HealFactTable? heals,
    Func<string, double, bool> isPlayer, CancellationToken stop)
  {
    var codes = new Dictionary<string, StringBuilder>(StringComparer.OrdinalIgnoreCase);
    var deaths = new List<RaidReportDeath>();
    var seenSpecials = new HashSet<SpecialRecord>();
    var seenDeaths = new HashSet<DeathRecord>();
    foreach (var segment in input.AllRanges.TimeSegments)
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

    return new RaidReportAnnotations(codes.ToDictionary(pair => pair.Key, pair => pair.Value.ToString(), StringComparer.OrdinalIgnoreCase),
      deaths.Count == 0 ? [] : CaptureContext(input, heals, deaths, stop));

    void Append(string? name, string? code)
    {
      if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(code)) return;
      if (!codes.TryGetValue(name, out var text)) codes[name] = text = new StringBuilder();
      text.Append(code);
    }
  }

  private static RaidReportDeath[] CaptureContext(SummaryInput input, HealFactTable? heals,
    List<RaidReportDeath> deaths, CancellationToken stop)
  {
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

    using var healRead = heals?.RetainDecoded();
    foreach (var (time, heal) in heals is null ? input.Heals ?? [] : HealSummarySource.Materialize(heals, windows))
    {
      stop.ThrowIfCancellationRequested();
      if (heal.Total > 0 && windows.Contains(time))
        Add(heal.Healed, new RaidDeathActivity(time, RaidDeathEventType.Healing, heal.Healer, heal.SubType, heal.Total));
    }

    RecordsStore.Instance.VisitSpellSnapshot(windows.TimeSegments, (time, action) =>
    {
      stop.ThrowIfCancellationRequested();
      if (action is not ReceivedSpell { IsWearOff: false } spell) return;
      // An ambiguous landing can name the message, but not a guessed rank or a later live resolution.
      var data = spell.HasAmbiguity ? spell.Ambiguity[0] : spell.SpellData;
      var detail = data is null ? null : !spell.HasAmbiguity ? data.NameAbbrv
        : string.IsNullOrEmpty(data.LandsOnOther) ? data.LandsOnYou : data.LandsOnOther;
      if (!string.IsNullOrEmpty(detail)) Add(spell.Receiver, new RaidDeathActivity(time, RaidDeathEventType.Spell, null, detail, null));
    });

    return [.. deaths.Select((death, index) => death with { Activity = [.. activity[index].OrderBy(entry => entry.Time)] })];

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
