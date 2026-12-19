using System;
using System.Collections.Generic;

namespace EQLogParser;

// The boards sort timestamp blocks before first creating rows. Retain block clocks and first appearances only,
// so equal-total ordering and the shared expanded/top-level ranks do not require retaining or recounting records.
internal sealed class MeterOrdering
{
  private readonly List<(MeterDirectionSlice Slice, int Version)> _layout = [];
  private readonly Dictionary<(MeterCreditKey Key, bool Valid), long> _first = [];

  internal void Assign(CombinedStats combined, IReadOnlyList<MeterDirectionSlice> slices,
    Dictionary<MeterCreditKey, (DamageCreditId Row, DamageContributorId Contributor)> effective,
    Dictionary<MeterCreditKey, MeterAmount> amounts, bool tanking)
  {
    if (!Matches(slices)) Rebuild(slices);
    var creation = new Dictionary<DamageCreditId, long>();
    var top = new Dictionary<DamageCreditId, long>();
    var childOrder = new Dictionary<(DamageCreditId Row, DamageContributorId Contributor), long>();
    foreach (var (key, position) in _first)
    {
      Min(creation, DamageCreditId.Actor(key.Key.Actor), position * 2);
      if (!key.Valid) continue;
      var resolved = effective[key.Key];
      Min(top, resolved.Row, position);
      if (resolved.Row.Kind == DamageCreditRowKind.OwnerCombined) Min(creation, resolved.Row, position * 2 + 1);
      if (!childOrder.TryGetValue(resolved, out var old) || position < old) childOrder[resolved] = position;
    }

    var ordered = new List<PlayerStats>(combined.StatsList);
    ordered.Sort((a, b) => creation[a.CreditRow].CompareTo(creation[b.CreditRow]));
    combined.StatsList.Sort((a, b) => top[a.CreditRow].CompareTo(top[b.CreditRow]));
    combined.StatsList.Sort(static (a, b) => b.Total.CompareTo(a.Total));
    if (tanking)
    {
      for (var i = 0; i < combined.StatsList.Count; i++) combined.StatsList[i].Rank = checked((ushort)(i + 1));
      return;
    }

    var children = new Dictionary<(DamageCreditId Row, DamageContributorId Contributor), PlayerStats>();
    foreach (var (key, amount) in amounts)
    {
      var resolved = effective[key];
      if (resolved.Row.Kind != DamageCreditRowKind.OwnerCombined) continue;
      if (!children.TryGetValue(resolved, out var child))
        children[resolved] = child = new PlayerStats { Name = key.Actor };
      child.Total += amount.Total;
    }
    var byRow = children.ToLookup(pair => pair.Key.Row);
    var expanded = new List<PlayerStats>();
    foreach (var row in ordered)
    {
      if (row.CreditRow.Kind == DamageCreditRowKind.Actor) expanded.Add(row);
      else
        foreach (var child in byRow[row.CreditRow].OrderBy(pair => childOrder[pair.Key])) expanded.Add(child.Value);
    }
    expanded.Sort(static (a, b) => b.Total.CompareTo(a.Total));
    for (var i = 0; i < expanded.Count; i++)
    {
      expanded[i].Rank = checked((ushort)(i + 1));
      if (i < combined.StatsList.Count) combined.StatsList[i].Rank = checked((ushort)(i + 1));
    }
  }

  private bool Matches(IReadOnlyList<MeterDirectionSlice> slices)
  {
    if (slices.Count != _layout.Count) return false;
    for (var i = 0; i < slices.Count; i++)
      if (!ReferenceEquals(slices[i], _layout[i].Slice) || slices[i].OrderVersion != _layout[i].Version) return false;
    return true;
  }

  private void Rebuild(IReadOnlyList<MeterDirectionSlice> slices)
  {
    _layout.Clear();
    _first.Clear();
    var blocks = new List<(double Time, int Slice, int Block)>();
    for (var i = 0; i < slices.Count; i++)
    {
      var slice = slices[i];
      _layout.Add((slice, slice.OrderVersion));
      for (var b = 0; b < slice.Blocks.Count; b++) blocks.Add((slice.Blocks[b], i, b));
    }
    blocks.Sort(static (a, b) => a.Time.CompareTo(b.Time));
    var positions = new int[slices.Count][];
    for (var i = 0; i < slices.Count; i++) positions[i] = new int[slices[i].Blocks.Count];
    for (var i = 0; i < blocks.Count; i++) positions[blocks[i].Slice][blocks[i].Block] = i;
    for (var i = 0; i < slices.Count; i++)
      foreach (var candidates in slices[i].First.Values)
        foreach (var item in candidates)
        {
          var position = ((long)positions[i][item.Block] << 32) + (uint)item.Position;
          var key = (item.Key, item.Valid);
          if (!_first.TryGetValue(key, out var old) || position < old) _first[key] = position;
        }
  }

  private static void Min(Dictionary<DamageCreditId, long> values, DamageCreditId row, long position)
  {
    if (!values.TryGetValue(row, out var old) || position < old) values[row] = position;
  }
}
