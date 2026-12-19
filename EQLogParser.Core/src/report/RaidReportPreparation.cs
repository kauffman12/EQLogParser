#nullable enable annotations

namespace EQLogParser;

/// <summary>Freeze under the capture gate. Only Materialize reads the append-only fact prefixes, outside that gate.</summary>
internal sealed class RaidReportPreparation
{
  private readonly FightFactIndex _index;
  private readonly DamageFactTable _facts;
  private readonly HealFactTable? _heals;
  private readonly int _healCount;
  private readonly TimeRange _ranges = new();
  private readonly List<FightFactIndex.ReportLife> _lives;
  private readonly RaidReportScope.Snapshot _snapshot;

  internal RaidReportPreparation(IReadOnlyList<DerivedFight> selected, IReadOnlyList<DerivedFight> all,
    FightFactIndex index, DamageFactTable facts, HealFactTable? heals, EntityTimeline timeline,
    RaidReportOptions options, CancellationToken stop)
  {
    stop.ThrowIfCancellationRequested();
    _index = index;
    _facts = facts;
    _heals = heals;
    _healCount = heals?.HealCount ?? 0;
    var visible = selected.OrderBy(fight => fight.BeginTime).ThenBy(fight => fight.Id)
      .Select(RaidReportFight.From).ToArray();
    _lives = index.CaptureReportLives(CharmPetRows.WithHiddenPets(selected, all), _ranges, stop);
    _snapshot = RaidReportScope.Capture(_ranges, visible, options, timeline, facts.InternedNames, stop);
  }

  internal RaidReportScope Materialize(CancellationToken stop)
  {
    stop.ThrowIfCancellationRequested();
    var fights = new List<Fight>(_lives.Count);
    using (_facts.RetainDecoded())
    {
      foreach (var life in _lives) fights.Add(_index.MaterializeReportLife(life, _facts, stop));
    }
    using var read = _heals?.RetainDecoded();
    var input = new SummaryInput(fights, _ranges)
    {
      Heals = HealSummarySource.Materialize(_heals, _ranges, _healCount, stop)
    };
    return _snapshot.Complete(input, _heals, _healCount, stop);
  }
}

internal sealed partial class FightFactIndex
{
  // Source is an index key only. A later projection can change the header and extend either ordinal list.
  internal readonly record struct ReportLife(DerivedFight Source, RaidReportFight Header, int GroupId, bool Dead,
    int DamageCount, int TankCount);

  internal List<ReportLife> CaptureReportLives(IReadOnlyList<DerivedFight> fights, TimeRange ranges, CancellationToken stop)
  {
    var lives = new List<ReportLife>(fights.Count);
    lock (_gate)
    {
      foreach (var fight in fights)
      {
        stop.ThrowIfCancellationRequested();
        var damage = _damageOrdinals.GetValueOrDefault(fight)?.Count ?? 0;
        var tank = _tankingOrdinals.GetValueOrDefault(fight)?.Count ?? 0;
        if (damage == 0 && tank == 0) continue;
        ranges.Add(new TimeSegment(fight.BeginTime, fight.LastTime));
        lives.Add(new ReportLife(fight, RaidReportFight.From(fight), fight.GroupId, fight.Dead, damage, tank));
      }
    }
    return lives;
  }

  internal Fight MaterializeReportLife(ReportLife life, DamageFactTable facts, CancellationToken stop)
  {
    var header = life.Header;
    var walk = new RowWalk
    {
      Summary = new Fight
      {
        Id = header.Id, Name = header.Name, BeginTime = header.BeginTime, LastTime = header.LastTime,
        GroupId = life.GroupId, Dead = life.Dead
      }
    };
    // Copy a bounded run under the index lock, never decode under it. No report consumes the live taunt stream.
    Span<int> buffer = stackalloc int[2048];
    Read(buffer, false, life.DamageCount);
    Read(buffer, true, life.TankCount);
    return FinishFight(walk) ?? throw new InvalidOperationException("The selected fight lost its records.");

    void Read(Span<int> ordinals, bool tanking, int count)
    {
      for (var start = 0; start < count;)
      {
        stop.ThrowIfCancellationRequested();
        var run = ordinals[..Math.Min(ordinals.Length, count - start)];
        CopyOrdinals(life.Source, tanking, start, run);
        foreach (var ordinal in run)
        {
          ref readonly var fact = ref facts.RefAt(ordinal);
          if (tanking) AddTank(walk, fact, facts, double.NegativeInfinity, double.PositiveInfinity);
          else AddDamage(walk, fact, facts, double.NegativeInfinity, double.PositiveInfinity);
        }
        start += run.Length;
      }
    }
  }
}
