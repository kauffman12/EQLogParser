#nullable enable annotations

namespace EQLogParser;

internal sealed record RaidReportOptions(int TankDamageType, MeterDamageFilter Damage, bool AoEHealing, bool SwarmHealing)
{
  internal IReadOnlyDictionary<string, int> DamageGroups { get; init; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

  internal static RaidReportOptions Capture(int tankDamageType) =>
    new(tankDamageType, MeterDamageFilter.Current, AppSettings.IsAoEHealingEnabled, AppSettings.IsHealingSwarmPetsEnabled);

  internal static IReadOnlyDictionary<string, int> CopyGroups(WhoRosterRecord? roster, IReadOnlyDictionary<string, int>? edits = null)
  {
    var groups = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    if (roster is not null)
      foreach (var (name, group) in roster.Players) groups[name] = group;
    if (edits is not null)
      foreach (var (name, group) in edits) groups[name] = group;
    return groups;
  }

  internal DamageValidator DamageValidator() => new(Damage.Assassinate, Damage.Bane, Damage.DamageShield,
    Damage.FinishingBlow, Damage.Headshot, Damage.SlayUndead);

  internal IReadOnlyList<RaidReportFilterGroup> FilterGroups() =>
  [
    new("Damage",
    [
      new("Assassinate", Damage.Assassinate),
      new("Banes", Damage.Bane),
      new("Damage Shields", Damage.DamageShield),
      new("Finishing Blow", Damage.FinishingBlow),
      new("Headshots", Damage.Headshot),
      new("Slay Undead", Damage.SlayUndead)
    ]),
    new("Healing",
    [
      new("AoE Healing", AoEHealing),
      new("Healing Swarm Pets", SwarmHealing)
    ]),
    new("Tanking",
    [
      new("Melee", TankDamageType is 0 or 1),
      new("Non-Melee", TankDamageType is 0 or 2)
    ])
  ];
}

internal readonly record struct ReportSpellEvent(double Time, string Actor, SpellData? Data,
  IReadOnlyList<SpellData>? Candidates, bool Received, bool Interrupted);

/// <summary>Board inputs for a scoped build that must not consult the open capture.</summary>
internal sealed record ScopedBoardInputs(DamageValidator Damage, HealingValidator Healing, Func<string, double, string> ClassAt,
  Func<string, IdentityKind> Kind, Func<string, string?> Owner, Func<string, bool> IsHealTarget);

/// <summary>The report's input only; none of this owns a capture, fact table, or live spell record.</summary>
internal sealed class RaidReportScope
{
  internal required SummaryInput Input { get; init; }
  internal required IReadOnlyList<RaidReportFight> Selected { get; init; }
  internal required RaidReportOptions Options { get; init; }
  internal required ScopedBoardInputs Board { get; init; }
  internal required IReadOnlyList<ReportSpellEvent> Spells { get; init; }
  internal required Func<string, bool> IsSpellParticipant { get; init; }
  internal RaidReportAnnotations Annotations { get; init; } = RaidReportAnnotations.Empty;

  internal static RaidReportScope Freeze(SummaryInput input, IReadOnlyList<RaidReportFight> selected, RaidReportOptions options,
    EntityTimeline? timeline = null, HealFactTable? healFacts = null, CancellationToken stop = default)
  {
    var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    var unresolvedAttackers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    foreach (var fight in input.Fights)
    {
      stop.ThrowIfCancellationRequested();
      names.UnionWith(fight.TankSegments.Keys);
      foreach (var block in fight.DamageBlocks)
      {
        stop.ThrowIfCancellationRequested();
        foreach (var action in block.Actions)
        {
          if (action is not DamageRecord record) continue;
          Add(names, record.Attacker);
          var owner = record.AttackerOwner;
          Add(names, owner);
          if (HitOwnership.FromRecord(record).State == HitOwnershipState.Unresolved) Add(unresolvedAttackers, record.Attacker);
        }
      }
    }

    foreach (var (_, heal) in input.Heals ?? [])
    {
      stop.ThrowIfCancellationRequested();
      Add(names, heal.Healer);
      Add(targets, heal.Healed);
    }

    var spells = SpellCountBuilder.CaptureReportSpells(input.AllRanges, stop);
    foreach (var spell in spells) Add(names, spell.Actor);
    names.UnionWith(targets);

    // Only inputs without a projected owner answer may use a name-only fallback.
    var owners = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
    foreach (var attacker in unresolvedAttackers)
    {
      var owner = DamageOwnerEvidence.SavedLookup(attacker);
      owners[attacker] = owner;
      Add(names, owner);
    }

    Func<string, double, IdentityKind>? verdict = timeline is null ? IdentityLookup.LiveVerdict
      : (name, _) => timeline.Identity(name);
    var kinds = new Dictionary<string, IdentityKind>(StringComparer.OrdinalIgnoreCase);
    foreach (var name in names) kinds[name] = IdentityLookup.KindAt(name, verdict);
    var participants = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    foreach (var name in spells.Select(spell => spell.Actor).Distinct(StringComparer.OrdinalIgnoreCase))
    {
      if (IdentityLookup.IsOneOfUsOrMerc(name, double.PositiveInfinity, verdict)) participants.Add(name);
    }

    targets.RemoveWhere(name => kinds[name] is not (IdentityKind.Player or IdentityKind.Merc)
      && !PlayerRegistry.Instance.IsPetOrPlayerOrMerc(name) && !PlayerRegistry.IsPossiblePlayerName(name));

    return new RaidReportScope
    {
      Input = input,
      Selected = selected,
      Options = options,
      Board = new ScopedBoardInputs(options.DamageValidator(), new HealingValidator(options.AoEHealing, options.SwarmHealing),
        PlayerRegistry.Instance.CaptureClassLookup(names), name => kinds.GetValueOrDefault(name),
        name => owners.GetValueOrDefault(name), targets.Contains),
      Spells = spells,
      IsSpellParticipant = participants.Contains,
      Annotations = RaidReportAnnotations.Capture(input, healFacts, IsPlayerAtDeath, stop)
    };

    bool IsPlayerAtDeath(string name, double time)
    {
      var actor = IdentityLookup.KindAt(name, (player, _) => timeline is null
        ? IdentityLookup.LiveVerdict?.Invoke(player, time) ?? IdentityKind.Unknown : timeline.IdentityAt(player, time));
      return actor is IdentityKind.Player or IdentityKind.Merc
        || (actor == IdentityKind.Unknown && IdentityLookup.IsOneOfUsOrMerc(name, time, verdict: null));
    }

    static void Add(HashSet<string> set, string? name)
    {
      if (!string.IsNullOrEmpty(name)) set.Add(name);
    }
  }
}
