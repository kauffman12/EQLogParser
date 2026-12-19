using System;

#nullable enable annotations

namespace EQLogParser;

internal enum DamageCreditRowKind
{
  /// <summary>The contributor earns its own row.</summary>
  Actor = 0,

  /// <summary>The contributor is folded into this owner's combined row.</summary>
  OwnerCombined = 1,
}

/// <summary>A damage board row as identity, never as a display suffix.</summary>
internal readonly struct DamageCreditId : IEquatable<DamageCreditId>
{
  internal string Person { get; }
  internal DamageCreditRowKind Kind { get; }

  internal DamageCreditId(string person, DamageCreditRowKind kind)
  {
    Person = person;
    Kind = kind;
  }

  internal static DamageCreditId Actor(string actor) => new(actor, DamageCreditRowKind.Actor);
  internal static DamageCreditId Combined(string owner) => new(owner, DamageCreditRowKind.OwnerCombined);
  internal static DamageCreditId ForHit(string actor, string? owner, bool actorHasPets) => owner is not null
    ? Combined(owner) : actorHasPets ? Combined(actor) : Actor(actor);

  internal bool IsEmpty => string.IsNullOrEmpty(Person);
  internal string DisplayName => Kind == DamageCreditRowKind.OwnerCombined ? Person + " +Pets" : Person;

  public static bool operator ==(DamageCreditId left, DamageCreditId right) => left.Equals(right);

  public static bool operator !=(DamageCreditId left, DamageCreditId right) => !left.Equals(right);

  public bool Equals(DamageCreditId other) =>
    Kind == other.Kind && string.Equals(Person, other.Person, StringComparison.OrdinalIgnoreCase);

  public override bool Equals(object? obj) => obj is DamageCreditId other && Equals(other);

  public override int GetHashCode() =>
    HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(Person ?? string.Empty), (int)Kind);
}

// A combined row may contain the recipient's own swings. Only a hit with a named owner is a pet contribution.
internal readonly record struct DamageHitCredit(DamageCreditId Row, bool IsPetContribution);

internal readonly record struct DamageContributorId(string Actor, string? Owner)
{
  public bool Equals(DamageContributorId other) => StringComparer.OrdinalIgnoreCase.Equals(Actor, other.Actor)
    && StringComparer.OrdinalIgnoreCase.Equals(Owner, other.Owner);

  public override int GetHashCode() => HashCode.Combine(
    StringComparer.OrdinalIgnoreCase.GetHashCode(Actor ?? string.Empty),
    StringComparer.OrdinalIgnoreCase.GetHashCode(Owner ?? string.Empty));
}
