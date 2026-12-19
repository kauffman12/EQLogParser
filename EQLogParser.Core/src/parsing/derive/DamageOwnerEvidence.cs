#nullable enable annotations

using System;

namespace EQLogParser;

// The one fallback answer shared by the board, report and meter: latest named evidence, then this
// build's explicit name-only lookup. A genuinely unresolved hit with neither answer stays unresolved.
internal static class DamageOwnerEvidence
{
  // The projected timeline already answered. A newer live timeline must not fill an older snapshot's unresolved hit.
  internal static readonly Func<string, string?> SavedLookup = static name => PlayerRegistry.Instance.GetPlayerFromPet(name);

  // Latest evidence wins. Equal timestamps are one deterministic winner regardless of iteration order;
  // case-only differences are aliases, whose display spelling is settled separately.
  internal static (string? Owner, double Time) Add(
    (string? Owner, double Time) current, string? owner, double time)
  {
    var usable = HitOwnership.NormalizeOwner(owner);
    if (usable is null) return current;
    if (current.Owner is null || time > current.Time) return (usable, time);
    if (time < current.Time) return current;
    return string.Compare(usable, current.Owner, StringComparison.OrdinalIgnoreCase) < 0
      ? (usable, time)
      : current;
  }

  internal static (string? Owner, double Time) Merge(
    (string? Owner, double Time) current, (string? Owner, double Time) incoming) =>
    incoming.Owner is null ? current : Add(current, incoming.Owner, incoming.Time);

  // The lookup is asked only when there is no usable named observation for this actor.
  internal static string? Resolve(string actor, string? namedOwner, Func<string, string?>? nameLookup) =>
    HitOwnership.NormalizeOwner(namedOwner)
    ?? (nameLookup is null ? null : HitOwnership.NormalizeOwner(nameLookup(actor)));
}
