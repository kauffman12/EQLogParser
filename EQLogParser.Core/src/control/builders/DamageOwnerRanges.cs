#nullable enable annotations

using System;
using System.Collections.Concurrent;

namespace EQLogParser;

/// <summary>Reuse fight segments unless one attacker contributed to more than one owner in this selection.</summary>
internal sealed class DamageOwnerRanges
{
  private sealed class Ranges
  {
    internal readonly ConcurrentDictionary<string, TimeRange> Players = new();
    internal readonly ConcurrentDictionary<string, ConcurrentDictionary<string, TimeRange>> Spells = new();
  }

  private sealed class Run(HitOwnership ownership, double time)
  {
    internal readonly HitOwnership Ownership = ownership;
    internal readonly TimeSegment Span = new(time, time);
    internal readonly Dictionary<string, TimeSegment> Spells = [];

    internal void Add(string spell, double second)
    {
      Span.EndTime = second;
      if (Spells.TryGetValue(spell, out var span)) span.EndTime = second;
      else Spells[spell] = new TimeSegment(second, second);
    }
  }

  private readonly Ranges _ordinary = new();
  private readonly Dictionary<string, HitOwnership> _first = new(StringComparer.OrdinalIgnoreCase);
  private readonly Dictionary<string, HashSet<HitOwnership>> _mixed = new(StringComparer.OrdinalIgnoreCase);
  private readonly HashSet<string> _split = new(StringComparer.OrdinalIgnoreCase);
  private readonly Dictionary<DamageCreditId, Ranges> _byOwner = [];

  internal void AddFight(Fight fight) => StatsUtil.UpdateRaidTimeRanges(fight.DamageSegments, fight.DamageSubSegments,
    _ordinary.Players, _ordinary.Spells);

  internal void Clear()
  {
    _ordinary.Players.Clear();
    _ordinary.Spells.Clear();
    _first.Clear();
    _mixed.Clear();
    _split.Clear();
    _byOwner.Clear();
  }

  internal void Observe(string name, HitOwnership ownership)
  {
    if (_first.TryAdd(name, ownership) || _first[name] == ownership) return;
    if (!_mixed.TryGetValue(name, out var answers)) _mixed[name] = answers = [];
    answers.Add(ownership);
  }

  // Reconstruct only affected lives, before exclusions, with the same first/last and per-spell rules as ordinary rows.
  internal void Partition(List<Fight> fights, DamageOwnerCredit credit, CancellationToken stop)
  {
    foreach (var (actor, answers) in _mixed)
    {
      var first = credit.Resolve(actor, _first[actor]);
      if (answers.Any(answer => credit.Resolve(actor, answer) != first)) _split.Add(actor);
    }
    if (_split.Count == 0) return;
    foreach (var fight in fights)
    {
      if (fight.DamageSegments.Count > 0 && !_split.Overlaps(fight.DamageSegments.Keys)) continue;
      var active = new Dictionary<string, Run>(StringComparer.OrdinalIgnoreCase);
      foreach (var block in InTimeOrder(fight.DamageBlocks))
      {
        stop.ThrowIfCancellationRequested();
        foreach (var action in block.Actions)
        {
          if (action is not DamageRecord hit || !_split.Contains(hit.Attacker)) continue;
          var name = hit.Attacker;
          var ownership = credit.Resolve(hit);
          if (!active.TryGetValue(name, out var run) || run.Ownership != ownership)
          {
            if (run is not null) AddRun(name, run);
            active[name] = run = new Run(ownership, block.BeginTime);
          }
          var spell = StatsUtil.CreateRecordKey(hit.Type, hit.SubType) ?? hit.Type ?? Labels.OtherDmg;
          run.Add(spell, block.BeginTime);
        }
      }

      foreach (var (name, run) in active) AddRun(name, run);
    }
  }

  internal TimeRange Apply(PlayerStats row, string? owner, double start, double end)
  {
    var ranges = _split.Contains(row.Name) && _byOwner.TryGetValue(ContributorRow(row.Name, owner), out var split)
      ? split : _ordinary;
    var covered = StatsUtil.UpdateAllStatsTimeRanges(row, ranges.Players, ranges.Spells, start, end);
    if (!row.IsTopLevel && ranges.Players.TryGetValue(row.Name, out var full))
      row.Ranges = new TimeRange(full.TimeSegments);
    return covered;
  }

  private static DamageCreditId ContributorRow(string actor, string? owner) => DamageCreditId.ForHit(actor, owner, false);

  private static IEnumerable<ActionGroup> InTimeOrder(List<ActionGroup> blocks)
  {
    for (var i = 1; i < blocks.Count; i++)
      if (blocks[i].BeginTime < blocks[i - 1].BeginTime) return blocks.OrderBy(block => block.BeginTime);
    return blocks;
  }

  private void AddRun(string name, Run run)
  {
    var row = ContributorRow(name, run.Ownership.Owner);
    if (!_byOwner.TryGetValue(row, out var ranges)) _byOwner[row] = ranges = new Ranges();
    ranges.Players.GetOrAdd(name, static _ => new TimeRange()).Add(run.Span);
    StatsUtil.AddSubTimeEntry(ranges.Spells, new(name, run.Spells));
  }
}
