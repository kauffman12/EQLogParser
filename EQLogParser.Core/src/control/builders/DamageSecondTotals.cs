using System.Runtime.InteropServices;

namespace EQLogParser;

/// <summary>Sparse damage totals for one credited summary row, written in log-second order by the damage builder.</summary>
internal sealed class DamageSecondTotals
{
  private readonly List<(double Time, long Damage)> _seconds = [];

  internal void Add(double time, long damage)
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

  internal static long GroupPeak(List<PlayerStats> members)
  {
    var best = 0L;
    var bySecond = new Dictionary<double, long>();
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

    return best;
  }
}
