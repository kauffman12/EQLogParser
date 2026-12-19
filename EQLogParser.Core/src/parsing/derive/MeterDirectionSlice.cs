#nullable enable annotations

using System;

namespace EQLogParser;

internal readonly record struct MeterFirst(MeterCreditKey Key, bool Valid, int Block, int Position);

// One life's removable amounts, activity, and ordering for a single direction.
internal sealed class MeterDirectionSlice
{
  internal readonly MeterActivityRuns Activity = new();
  internal readonly Dictionary<MeterCreditKey, MeterAmount> Amounts = [];
  internal readonly Dictionary<string, (string? Owner, double Time)> Owners = new(StringComparer.OrdinalIgnoreCase);
  internal readonly List<double> Blocks = [];
  internal readonly Dictionary<(MeterCreditKey Key, bool Valid), List<MeterFirst>> First = [];
  // Keep the rolling amounts with their life so both totals use the same selection.
  internal readonly MeterRecentWindow Recent = new();
  internal int OrderVersion;
  private int _position;
  internal double Begin = double.NaN;
  internal double Last = double.NaN;
  internal double Latest = double.NegativeInfinity;

  internal bool Add(MeterHit hit, bool tanking, MeterDamageFilter filter, long windowEdge)
  {
    var key = hit.ActivityKey(tanking);
    if (Blocks.Count == 0 || Blocks[^1] != hit.Time)
    {
      Blocks.Add(hit.Time);
      _position = 0;
      OrderVersion++;
    }
    var valid = tanking || filter.Allows(hit);
    var orderKey = (key, valid);
    if (!First.TryGetValue(orderKey, out var candidates)) First[orderKey] = candidates = [];
    if (candidates.Count > 0 && hit.Time < Blocks[candidates[0].Block]) candidates.Clear();
    if (candidates.Count == 0 || hit.Time == Blocks[candidates[0].Block] && candidates[^1].Block != Blocks.Count - 1)
    {
      candidates.Add(new MeterFirst(key, valid, Blocks.Count - 1, _position));
      OrderVersion++;
    }
    _position++;
    Latest = Math.Max(Latest, hit.Time);
    var backwards = Activity.Note(key, hit.Time, tanking);
    Begin = double.IsNaN(Begin) ? hit.Time : tanking ? Begin : Math.Min(Begin, hit.Time);
    Last = double.IsNaN(Last) ? hit.Time : tanking ? hit.Time : Math.Max(Last, hit.Time);

    if (!tanking && hit.Ownership.IsOwned)
      Owners[key.Actor] = DamageOwnerEvidence.Add(Owners.GetValueOrDefault(key.Actor), hit.Ownership.Owner, hit.Time);

    if (valid)
    {
      Amounts.TryGetValue(key, out var amount);
      Amounts[key] = amount.Add(hit.Total, StatsUtil.CountsAsDamageHit(hit.Type));
      Recent.Add(key, hit.Time, hit.Total, windowEdge);
    }
    return backwards;
  }
}
