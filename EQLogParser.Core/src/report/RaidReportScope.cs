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

  internal sealed record Snapshot(IReadOnlyList<RaidReportFight> Selected, RaidReportOptions Options,
    ScopedBoardInputs Board, IReadOnlyList<ReportSpellEvent> Spells, Func<string, bool> IsSpellParticipant,
    RaidReportAnnotations Annotations)
  {
    internal RaidReportScope Complete(SummaryInput input, HealFactTable? heals, int healCount, CancellationToken stop) => new()
    {
      Input = input,
      Selected = Selected,
      Options = Options,
      Board = Board,
      Spells = Spells,
      IsSpellParticipant = IsSpellParticipant,
      Annotations = Annotations.WithContext(input, heals, healCount, Spells, stop)
    };
  }

  // An already materialized selection may have no fact table or timeline.
  internal static RaidReportScope Freeze(SummaryInput input, IReadOnlyList<RaidReportFight> selected, RaidReportOptions options,
    EntityTimeline? timeline = null, HealFactTable? healFacts = null, CancellationToken stop = default)
  {
    var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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
          Add(names, record.AttackerOwner);
        }
      }
    }

    foreach (var (_, heal) in input.Heals ?? [])
    {
      stop.ThrowIfCancellationRequested();
      Add(names, heal.Healer);
      Add(names, heal.Healed);
    }

    var snapshot = Capture(input.AllRanges, selected, options, timeline, names, stop);
    using var read = healFacts?.RetainDecoded();
    return snapshot.Complete(input, healFacts, healFacts?.HealCount ?? 0, stop);
  }

  // Snapshot per name, not per hit. The damage and heal tables share a name pool; owners can also be line or interval text.
  internal static Snapshot Capture(TimeRange ranges, IReadOnlyList<RaidReportFight> selected, RaidReportOptions options,
    EntityTimeline? timeline, IEnumerable<string> pool, CancellationToken stop)
  {
    var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    foreach (var name in pool)
    {
      stop.ThrowIfCancellationRequested();
      if (string.IsNullOrEmpty(name)) continue;
      names.Add(name);
      Add(names, ClassificationRules.OwnerInName(name));
      var owner = DamageOwnerEvidence.SavedLookup(name);
      if (string.IsNullOrEmpty(owner)) continue;
      owners[name] = owner;
      names.Add(owner);
    }
    timeline?.AddOwnerNames(names);
    var spells = SpellCountBuilder.CaptureReportSpells(ranges, stop);
    var actors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    foreach (var spell in spells) Add(actors, spell.Actor);
    names.UnionWith(actors);

    Func<string, double, IdentityKind>? verdict = timeline is null ? IdentityLookup.LiveVerdict
      : (name, _) => timeline.Identity(name);
    var kinds = new Dictionary<string, IdentityKind>(StringComparer.OrdinalIgnoreCase);
    var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    foreach (var name in names)
    {
      stop.ThrowIfCancellationRequested();
      var kind = kinds[name] = IdentityLookup.KindAt(name, verdict);
      if (kind is IdentityKind.Player or IdentityKind.Merc || PlayerRegistry.Instance.IsPetOrPlayerOrMerc(name)
        || PlayerRegistry.IsPossiblePlayerName(name)) targets.Add(name);
    }
    actors.RemoveWhere(name => !IdentityLookup.IsOneOfUsOrMerc(name, double.PositiveInfinity, verdict));
    var board = new ScopedBoardInputs(options.DamageValidator(), new HealingValidator(options.AoEHealing, options.SwarmHealing),
      PlayerRegistry.Instance.CaptureClassLookup(names), kinds.GetValueOrDefault, owners.GetValueOrDefault, targets.Contains);
    return new Snapshot(selected, options, board, spells, actors.Contains,
      RaidReportAnnotations.Capture(ranges, IsPlayerAtDeath, stop));

    bool IsPlayerAtDeath(string name, double time)
    {
      var actor = IdentityLookup.KindAt(name, (player, _) => timeline is null
        ? IdentityLookup.LiveVerdict?.Invoke(player, time) ?? IdentityKind.Unknown : timeline.IdentityAt(player, time));
      return actor is IdentityKind.Player or IdentityKind.Merc
        || (actor == IdentityKind.Unknown && IdentityLookup.IsOneOfUsOrMerc(name, time, verdict: null));
    }
  }

  private static void Add(HashSet<string> set, string? name)
  {
    if (!string.IsNullOrEmpty(name)) set.Add(name);
  }
}
