#nullable enable annotations

namespace EQLogParser;

internal enum HitOwnershipState : byte
{
  Unresolved,
  KnownUnowned,
  Owned
}

// One hit's ownership answer. A timed no-owner answer is not missing evidence.
internal readonly record struct HitOwnership(HitOwnershipState State, string? Owner)
{
  internal static HitOwnership Owned(string owner) => new(HitOwnershipState.Owned, owner);
  internal static HitOwnership KnownUnowned => new(HitOwnershipState.KnownUnowned, null);
  internal static HitOwnership Unresolved => new(HitOwnershipState.Unresolved, null);

  internal bool IsOwned => State == HitOwnershipState.Owned;

  public bool Equals(HitOwnership other) => State == other.State
    && (!IsOwned || string.Equals(Owner, other.Owner, StringComparison.OrdinalIgnoreCase));

  public override int GetHashCode() => HashCode.Combine(State,
    IsOwned ? StringComparer.OrdinalIgnoreCase.GetHashCode(Owner ?? string.Empty) : 0);

  internal HitOwnership WithFallback(string? owner) =>
    State == HitOwnershipState.Unresolved && owner is not null ? Owned(owner) : this;

  internal static string? LineOwner(string attacker, bool ownerInLine) =>
    ownerInLine ? NormalizeOwner(ClassificationRules.OwnerInName(attacker)) : null;

  internal static HitOwnership FromTimed(string? owner, bool resolved) =>
    !resolved ? Unresolved : NormalizeOwner(owner) is { } usable ? Owned(usable) : KnownUnowned;

  internal static HitOwnership FromRecord(DamageRecord record) =>
    record.AttackerOwnerResolved ? FromTimed(record.AttackerOwner, resolved: true) : Unresolved;

  internal static string? NormalizeOwner(string? owner) =>
    string.IsNullOrEmpty(owner) || Labels.IsUnassignedOwner(owner) ? null : owner;
}
