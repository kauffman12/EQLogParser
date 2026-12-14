using System.Runtime.InteropServices;

namespace EQLogParser;

/// <summary>Damage and activity for one credited summary row; a logged attempt can mark a second with zero damage.</summary>
internal sealed class DamageSecondTotals
{
  private readonly List<(long Time, long Damage)> _seconds = [];

  internal void Add(long time, long damage)
  {
    var seconds = CollectionsMarshal.AsSpan(_seconds);
    if (!seconds.IsEmpty && seconds[^1].Time == time)
    {
      seconds[^1].Damage += damage;
    }
    else
    {
      _seconds.Add((time, damage));
    }
  }

  internal static (long BestSec, long BusySeconds) MeasureGroup(List<PlayerStats> members, TimeRange covered)
  {
    var best = 0L;
    var bySecond = new Dictionary<long, long>();
    foreach (var member in members)
    {
      if (member.DamageSeconds is not { } totals) continue;
      foreach (var (time, damage) in totals._seconds)
      {
        ref var sum = ref CollectionsMarshal.GetValueRefOrAddDefault(bySecond, time, out _);
        sum += damage;
        best = Math.Max(best, sum);
      }
    }

    return (best, BusyTimePolicy.Weld(bySecond.Keys, covered));
  }
}
