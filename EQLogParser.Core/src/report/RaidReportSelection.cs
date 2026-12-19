#nullable enable annotations

namespace EQLogParser;

/// <summary>The selected lives at the export click, without holding the outgoing projection alive.</summary>
internal sealed class RaidReportSelection(int sessionId, IReadOnlyList<DerivedFight> selected)
{
  private readonly HashSet<FightLifeKey> _keys = new(selected.Select(fight => fight.LifeKey));

  internal int SessionId { get; } = sessionId;
  internal int Count { get; } = selected.Count;

  // New rows and renumbering are fine. Missing or ambiguous lives must not produce a partial report.
  internal List<DerivedFight>? Resolve(int currentSessionId, IReadOnlyList<DerivedFight> current, CancellationToken stop)
  {
    if (currentSessionId != SessionId || Count == 0 || _keys.Count != Count) return null;

    var remaining = new HashSet<FightLifeKey>(_keys);
    var resolved = new List<DerivedFight>(Count);
    foreach (var fight in current)
    {
      stop.ThrowIfCancellationRequested();
      if (fight.RaidPet) continue;
      var key = fight.LifeKey;
      if (!_keys.Contains(key)) continue;
      if (!remaining.Remove(key)) return null;
      resolved.Add(fight);
    }

    return remaining.Count == 0 ? resolved : null;
  }
}
