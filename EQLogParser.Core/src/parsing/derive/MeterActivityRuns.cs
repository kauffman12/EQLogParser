#nullable enable annotations

namespace EQLogParser;

// Keep raw handoffs before exclusions. Only mixed actors need a history that can be re-resolved after a fallback change.
internal sealed class MeterActivityRuns
{
  private readonly Dictionary<string, ActorRuns> _actors = new(StringComparer.OrdinalIgnoreCase);
  private HashSet<string>? _pendingReplay;

  internal HashSet<MeterCreditKey> Keys { get; } = [];
  internal bool NeedsReplay => _pendingReplay is { Count: > 0 };
  internal int Version { get; private set; }

  internal bool NeedsReplayFor(string name) => _pendingReplay?.Contains(name) == true;

  internal void Replay(IEnumerable<MeterHit> ordered)
  {
    if (_pendingReplay is not { Count: > 0 } pending) return;
    foreach (var actor in pending) _actors.Remove(actor);
    _pendingReplay = null;
    foreach (var hit in ordered) Note(hit.ActivityKey(tanking: false), hit.Time, tanking: false);
  }

  internal bool Note(MeterCreditKey key, double time, bool tanking)
  {
    Keys.Add(key);
    Version++;
    if (!_actors.TryGetValue(key.Actor, out var actor))
    {
      _actors[key.Actor] = new ActorRuns(key.Ownership, time);
      return false;
    }

    var backwards = actor.Note(key.Ownership, time);
    if (!tanking && actor.NeedsReplay) (_pendingReplay ??= new(StringComparer.OrdinalIgnoreCase)).Add(key.Actor);
    return backwards;
  }

  internal void PublishEffective(IReadOnlyDictionary<string, string?> fallback,
    Action<string, HitOwnership, double, double> publish)
  {
    foreach (var (actor, runs) in _actors) runs.Publish(actor, fallback.GetValueOrDefault(actor), publish);
  }

  private readonly record struct Run(HitOwnership Ownership, double Begin, double End)
  {
    internal Run Extend(Run next) => this with { End = next.End };
    internal Run Resolve(string? fallback) => this with { Ownership = Ownership.WithFallback(fallback) };
  }

  private sealed class ActorRuns(HitOwnership ownership, double time)
  {
    private Run _tail = new(ownership, time, time);
    private List<Run>? _closed;
    private bool _reordered;
    private bool _hasUnresolved = ownership.State == HitOwnershipState.Unresolved;
    private int _through;
    private Run? _open;
    private string? _fallback;
    private Dictionary<HitOwnership, MeterCoverage>? _coverage;

    internal bool NeedsReplay => _reordered && _closed is not null;

    internal bool Note(HitOwnership answer, double second)
    {
      var backwards = second < _tail.End;
      _reordered |= backwards;
      _hasUnresolved |= answer.State == HitOwnershipState.Unresolved;
      if (_tail.Ownership == answer) _tail = _tail with { End = second };
      else
      {
        (_closed ??= []).Add(_tail);
        _tail = new Run(answer, second, second);
      }
      return backwards;
    }

    internal void Publish(string actor, string? fallback, Action<string, HitOwnership, double, double> publish)
    {
      var tail = _tail.Resolve(fallback);
      if (_closed is not { } closed)
      {
        publish(actor, tail.Ownership, tail.Begin, tail.End);
        return;
      }

      // Adopt closed spans only once. A changed fallback invalidates only mixed actors with unresolved runs.
      if (_hasUnresolved && !StringComparer.OrdinalIgnoreCase.Equals(_fallback, fallback))
      {
        _fallback = fallback;
        _through = 0;
        _open = null;
        _coverage?.Clear();
      }
      for (; _through < closed.Count; _through++)
      {
        var next = closed[_through].Resolve(fallback);
        if (_open is { } open)
        {
          if (open.Ownership == next.Ownership)
          {
            _open = open.Extend(next);
            continue;
          }
          _coverage ??= [];
          if (!_coverage.TryGetValue(open.Ownership, out var coverage))
            _coverage[open.Ownership] = coverage = new MeterCoverage();
          coverage.Add(open.Begin, open.End);
        }
        _open = next;
      }

      if (_coverage is not null)
        foreach (var (answer, coverage) in _coverage)
          foreach (var span in coverage.Range.TimeSegments)
            publish(actor, answer, span.BeginTime, span.EndTime);
      if (_open is { } last)
      {
        if (last.Ownership == tail.Ownership) tail = last.Extend(tail);
        else publish(actor, last.Ownership, last.Begin, last.End);
      }
      publish(actor, tail.Ownership, tail.Begin, tail.End);
    }
  }
}

internal sealed class MeterCoverage
{
  internal TimeRange Range { get; } = new();
  internal double Seconds { get; private set; }

  internal void Add(double begin, double end) => Seconds += Range.AddAndMeasure(new TimeSegment(begin, end));
}
