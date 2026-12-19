#nullable enable annotations

using System;

namespace EQLogParser;

// Raw meter accounting identity: actor plus the answer this hit actually carries. Case is display, not a competitor;
// KnownUnowned and Unresolved are different answers even though both have no owner name.
internal readonly record struct MeterCreditKey(string Actor, HitOwnershipState State, string? Owner)
{
  internal static MeterCreditKey For(MeterHit hit, bool tanking) =>
    new(tanking ? hit.Defender : hit.Attacker,
      tanking ? HitOwnershipState.KnownUnowned : hit.Ownership.State,
      tanking ? null : hit.Ownership.Owner);

  internal HitOwnership Ownership => new(State, Owner);

  public bool Equals(MeterCreditKey other) =>
    string.Equals(Actor, other.Actor, StringComparison.OrdinalIgnoreCase) && Ownership == other.Ownership;

  public override int GetHashCode() => HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(Actor), Ownership);
}
