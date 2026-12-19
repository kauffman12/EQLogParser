#nullable enable annotations

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace EQLogParser;

internal readonly record struct MeterAmount(long Total, uint Hits)
{
  internal MeterAmount Add(long total, bool hit) => new(Total + total, Hits + (hit ? 1u : 0u));
  internal MeterAmount Add(MeterAmount other) => new(Total + other.Total, Hits + other.Hits);
}

internal readonly record struct MeterDamageFilter(bool Assassinate, bool Bane, bool DamageShield,
  bool FinishingBlow, bool Headshot, bool SlayUndead)
{
  internal static MeterDamageFilter Current => new(AppSettings.IsAssassinateDamageEnabled,
    AppSettings.IsBaneDamageEnabled, AppSettings.IsDamageShieldDamageEnabled,
    AppSettings.IsFinishingBlowDamageEnabled, AppSettings.IsHeadshotDamageEnabled, AppSettings.IsSlayUndeadDamageEnabled);

  internal bool Allows(MeterHit hit) => DamageValidator.IsDamageValid(hit.Modifiers, hit.Type,
    Assassinate, Bane, DamageShield, FinishingBlow, Headshot, SlayUndead);

  internal bool Allows(DamageFact fact) => DamageValidator.IsDamageValid(fact.ModMask, LabelTypes.LabelOf(fact.TypeId),
    Assassinate, Bane, DamageShield, FinishingBlow, Headshot, SlayUndead);
}

internal sealed class MeterDirectionTotals(bool tanking)
{
  private readonly Dictionary<MeterCreditKey, MeterAmount> _amounts = [];
  private readonly Dictionary<string, (string? Owner, double Time)> _owners = new(StringComparer.OrdinalIgnoreCase);
  private readonly MeterCoverage _raid = new();
  private double _last = double.NaN;
  private readonly MeterOrdering _ordering = new();
  private readonly List<(MeterActivityRuns Runs, int Version)> _coverageLayout = [];
  private readonly Dictionary<DamageCreditId, MeterCoverage> _rowTime = [];
  private Dictionary<string, string?> _coverageFallback = new(StringComparer.OrdinalIgnoreCase);

  // Any unplaced rolling amount is diagnostic: it should already have earned an encounter row.
  internal long RecentUnresolved { get; private set; }

  internal void AddAmounts(MeterHit hit, MeterDamageFilter filter)
  {
    var key = hit.ActivityKey(tanking);
    if (!tanking && hit.Ownership.IsOwned)
      _owners[key.Actor] = DamageOwnerEvidence.Add(_owners.GetValueOrDefault(key.Actor), hit.Ownership.Owner, hit.Time);
    if (!tanking && !filter.Allows(hit)) return;
    _amounts.TryGetValue(key, out var amount);
    _amounts[key] = amount.Add(hit.Total, StatsUtil.CountsAsDamageHit(hit.Type));
  }

  internal void AddBounds(MeterDirectionSlice slice)
  {
    if (double.IsNaN(slice.Begin)) return;
    _raid.Add(slice.Begin, slice.Last);
    if (double.IsNaN(_last) || slice.Latest > _last) _last = slice.Latest;
  }

  internal void Merge(MeterDirectionSlice slice)
  {
    foreach (var pair in slice.Amounts)
    {
      _amounts.TryGetValue(pair.Key, out var old);
      _amounts[pair.Key] = old.Add(pair.Value);
    }
    foreach (var pair in slice.Owners)
      _owners[pair.Key] = DamageOwnerEvidence.Merge(_owners.GetValueOrDefault(pair.Key), pair.Value);
    AddBounds(slice);
  }

  internal CombinedStats Publish(string target, TimeRange allRanges, IReadOnlyList<MeterDirectionSlice> slices,
    long windowEdge, Func<string, string?> ownerLookup, out MeterDirectionRates rates)
  {
    rates = MeterDirectionRates.None;
    RecentUnresolved = 0;
    if (double.IsNaN(_last)) return null;

    var rows = new Dictionary<DamageCreditId, PlayerStats>();
    var mapped = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
    var names = new DamageCreditNames();
    foreach (var slice in slices)
    {
      foreach (var key in slice.Activity.Keys)
      {
        names.Attackers.Add(key.Actor);
        if (key.Ownership.Owner is { } owner) names.Owners.Add(owner);
      }
    }

    foreach (var slice in slices)
    {
      foreach (var key in slice.Activity.Keys)
      {
        if (key.State != HitOwnershipState.Unresolved || mapped.ContainsKey(key.Actor)) continue;
        var owner = DamageOwnerEvidence.Resolve(key.Actor, _owners.GetValueOrDefault(key.Actor).Owner, ownerLookup);
        mapped[key.Actor] = owner; // Cache a refusal too, even when the actor appears in more than one life.
        if (owner is not null) names.Owners.Add(owner);
      }
    }

    var effective = new Dictionary<MeterCreditKey, (DamageCreditId Row, DamageContributorId Contributor)>();
    long total = 0;
    foreach (var (key, amount) in _amounts)
    {
      var answer = key.Ownership.WithFallback(mapped.GetValueOrDefault(key.Actor));
      var id = RowOf(key.Actor, answer);
      effective[key] = (id, new DamageContributorId(key.Actor, answer.Owner));
      if (!rows.TryGetValue(id, out var row))
      {
        rows[id] = row = StatsUtil.CreatePlayerStats(id.DisplayName, id.Person);
        row.CreditRow = id;
      }
      row.Total += amount.Total;
      row.Hits += amount.Hits;
      total += amount.Total;
    }

    if (!CoverageMatches(slices, mapped))
    {
      var admitted = new HashSet<DamageContributorId>(effective.Values.Select(key => key.Contributor));
      _coverageLayout.Clear();
      _rowTime.Clear();
      _coverageFallback = mapped;
      foreach (var slice in slices)
      {
        _coverageLayout.Add((slice.Activity, slice.Activity.Version));
        slice.Activity.PublishEffective(mapped, (actor, answer, begin, end) =>
        {
          // Even excluded outcomes mark run boundaries, but only counted contributors publish their spans.
          if (!admitted.Contains(new DamageContributorId(actor, answer.Owner))) return;
          var id = RowOf(actor, answer);
          if (!_rowTime.TryGetValue(id, out var coverage)) _rowTime[id] = coverage = new MeterCoverage();
          coverage.Add(begin, end);
        });
      }
    }

    var raid = StatsUtil.CreatePlayerStats(Labels.RaidTotals);
    raid.Total = total;
    raid.TotalSeconds = _raid.Seconds;
    raid.Dps = StatsUtil.RatePerSecond(total, raid.TotalSeconds);
    raid.AllRanges.Add(allRanges);
    var combined = new CombinedStats
    {
      RaidStats = raid,
      TargetTitle = target,
      TimeTitle = string.Format(CultureInfo.CurrentCulture, StatsUtil.TimeFormat, raid.TotalSeconds),
      TotalTitle = string.Format(CultureInfo.CurrentCulture, StatsUtil.TotalFormat,
        StatsUtil.FormatTotals(total), tanking ? " Tanked " : " Damage ", StatsUtil.FormatTotals(raid.Dps)),
      PlayerClasses = new Dictionary<string, string>(StringComparer.Ordinal)
    };
    foreach (var row in rows.Values)
    {
      row.TotalSeconds = _rowTime.TryGetValue(row.CreditRow, out var coverage) ? coverage.Seconds : 0;
      StatsUtil.CalculateRates(row, raid, null);
      row.ClassName = PlayerRegistry.Instance.GetPlayerClass(row.OrigName, _last);
      combined.PlayerClasses.TryAdd(row.OrigName, row.ClassName);
      combined.StatsList.Add(row);
    }
    _ordering.Assign(combined, slices, effective, _amounts, tanking);

    // Sum the rolling amounts into the same identities before dividing once per row.
    var recentAmounts = new Dictionary<MeterCreditKey, long>();
    foreach (var slice in slices) slice.Recent.SumInto(recentAmounts, windowEdge);
    var byRow = new Dictionary<DamageCreditId, long>();
    var recentTotal = 0L;
    foreach (var (raw, amount) in recentAmounts)
    {
      if (!effective.TryGetValue(raw, out var key))
      {
        RecentUnresolved += amount;
        continue;
      }
      byRow[key.Row] = byRow.GetValueOrDefault(key.Row) + amount;
      recentTotal += amount;
    }
    foreach (var key in byRow.Keys.ToArray())
      byRow[key] = StatsUtil.RateOverWholeSeconds(byRow[key], RollingWindow.Seconds);
    var rateRows = byRow.Count > 0 ? byRow : MeterDirectionRates.EmptyByRow;
    rates = new MeterDirectionRates(rateRows, StatsUtil.RateOverWholeSeconds(recentTotal, RollingWindow.Seconds), windowEdge);
    combined.FullTitle = StatsUtil.FormatTitle(combined.TargetTitle, combined.TimeTitle, combined.TotalTitle);
    combined.ShortTitle = StatsUtil.FormatTitle(combined.TargetTitle, combined.TimeTitle);
    return combined;

    DamageCreditId RowOf(string actor, HitOwnership answer) => DamageCreditId.ForHit(
      names.CanonicalOwner(actor) ?? actor, names.CanonicalOwner(answer.Owner), !tanking && names.Owners.Contains(actor));
  }

  private bool CoverageMatches(IReadOnlyList<MeterDirectionSlice> slices, Dictionary<string, string?> fallback)
  {
    if (slices.Count != _coverageLayout.Count || fallback.Count != _coverageFallback.Count) return false;
    for (var i = 0; i < slices.Count; i++)
      if (_coverageLayout[i] != (slices[i].Activity, slices[i].Activity.Version)) return false;
    foreach (var (actor, owner) in fallback)
      if (!_coverageFallback.TryGetValue(actor, out var prior) || !StringComparer.OrdinalIgnoreCase.Equals(owner, prior)) return false;
    return true;
  }
}
