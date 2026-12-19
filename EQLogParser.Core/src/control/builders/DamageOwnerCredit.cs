#nullable enable annotations

namespace EQLogParser;

/// <summary>One display name per owner; prefer the spelling of their own combat records.</summary>
internal sealed class DamageCreditNames
{
  internal readonly HashSet<string> Attackers = new(StringComparer.OrdinalIgnoreCase);
  internal readonly HashSet<string> Owners = new(StringComparer.OrdinalIgnoreCase);

  internal string? CanonicalOwner(string? owner) => string.IsNullOrEmpty(owner) ? owner
    : Attackers.TryGetValue(owner, out var attacker) ? attacker
    : Owners.TryGetValue(owner, out var named) ? named : owner;
}

/// <summary>Ownership answers for the board and its deferred chart walk, fixed after grouping.</summary>
internal sealed class DamageOwnerCredit
{
  private readonly DamageCreditNames _names = new();
  private readonly Dictionary<string, (string? Owner, double Time)> _timedEvidence = new(StringComparer.OrdinalIgnoreCase);
  private readonly HashSet<string> _seenOwners = new(StringComparer.OrdinalIgnoreCase);
  private readonly HashSet<string> _needsFallback = new(StringComparer.OrdinalIgnoreCase);
  private readonly Dictionary<string, string> _fallback = new(StringComparer.OrdinalIgnoreCase);
  private readonly HashSet<string> _resolvedOwners = new(StringComparer.OrdinalIgnoreCase);

  internal HitOwnership Observe(DamageRecord record, double time)
  {
    var attacker = record.Attacker;
    _names.Attackers.Add(attacker);
    var ownership = HitOwnership.FromRecord(record);
    if (ownership.IsOwned)
    {
      _names.Owners.Add(ownership.Owner!);
      _seenOwners.Add(ownership.Owner!);
      _timedEvidence[attacker] = DamageOwnerEvidence.Add(_timedEvidence.GetValueOrDefault(attacker), ownership.Owner, time);
    }
    else if (ownership.State == HitOwnershipState.Unresolved)
    {
      // An unresolved hit asks this build later. Its unconfirmed owner word is not evidence.
      _needsFallback.Add(attacker);
    }
    return ownership;
  }

  // Resolve fallback once, after every timed answer in the selection has been seen.
  internal void Finish(Func<string, string?>? nameLookup)
  {
    _fallback.Clear();
    _resolvedOwners.Clear();
    foreach (var owner in _seenOwners) _resolvedOwners.Add(owner);
    foreach (var attacker in _needsFallback)
    {
      var fallback = DamageOwnerEvidence.Resolve(attacker, _timedEvidence.GetValueOrDefault(attacker).Owner, nameLookup);
      if (fallback is not null)
      {
        _fallback[attacker] = fallback;
        _resolvedOwners.Add(fallback);
      }
    }
  }

  internal HitOwnership Resolve(DamageRecord record) => Resolve(record.Attacker, HitOwnership.FromRecord(record));

  internal HitOwnership Resolve(string attacker, HitOwnership ownership)
  {
    if (ownership.State == HitOwnershipState.Unresolved)
      ownership = ownership.WithFallback(_fallback.GetValueOrDefault(attacker));
    return ownership.Owner is { } owner ? HitOwnership.Owned(_names.CanonicalOwner(owner) ?? owner) : ownership;
  }

  internal DamageHitCredit Credit(DamageRecord record) => Credit(record.Attacker, Resolve(record));

  internal DamageHitCredit Credit(string actor, HitOwnership ownership)
  {
    var canonical = _names.CanonicalOwner(actor) ?? actor;
    var row = DamageCreditId.ForHit(canonical, ownership.Owner, _resolvedOwners.Contains(canonical));
    return new DamageHitCredit(row, ownership.IsOwned);
  }
}
