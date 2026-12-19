// The data behind "Export Selected Fights → As HTML Raid Report": one frozen answer, three summaries, three
// charts, spell counts by class, and a page per participant.
//
// Every number here was produced by the same builder the desktop boards use (see RaidReportBuilder); this file
// holds only what a renderer needs, so the renderer can be tested without a capture, a registry or a dispatcher.
// Nothing in here is markup, a WPF type, or a live CombinedStats — a report stays readable after its session dies.
#nullable enable annotations
namespace EQLogParser;

using System.Collections.Generic;

/*
 * Report-local link keys.
 *
 * Names cannot be anchors: an EverQuest name can hold quotes, angle brackets, emoji, or a word another row also uses,
 * and a link built out of display text is a bug waiting for the next bazaar hailer's name. Keys are therefore ASCII,
 * derived once per actor, and carry a hash so names that slug alike still get separate pages.
 * The hash is FNV-1a over ordinal characters: process-stable on purpose, because `string.GetHashCode` is randomized and
 * would move a player's anchor between two exports of the same log.
 */
internal static class RaidReportId
{
  internal static string PlayerKey(string name) => "p-" + Slug(name.ToUpperInvariant());

  internal static string SectionKey(string word) => "s-" + Slug(word);

  private static string Slug(string value)
  {
    var builder = new System.Text.StringBuilder(value.Length + 12);
    foreach (var character in value)
    {
      if (char.IsAsciiLetterOrDigit(character)) builder.Append(char.ToLowerInvariant(character));
      else if (builder.Length > 0 && builder[^1] != '-') builder.Append('-');
    }

    if (builder.Length > 24) builder.Length = 24;
    while (builder.Length > 0 && builder[^1] == '-') builder.Length--;

    return builder.Append('-').Append(Hash(value)).ToString();
  }

  private static string Hash(string value)
  {
    var hash = 1469598103934665603UL;
    foreach (var character in value)
    {
      hash = (hash ^ character) * 1099511628211UL;
    }

    return hash.ToString("x16", System.Globalization.CultureInfo.InvariantCulture);
  }
}

/// <summary>Which of the three summary lanes a section belongs to.</summary>
internal enum RaidReportLane
{
  Damage,
  Healing,
  Tanking
}

/// <summary>The whole report. Built once per export and never re-asked while it is written.</summary>
internal sealed class RaidReportData
{
  /// <summary>Headline: the Parse Preview title when the operator set one, otherwise the selected encounters.</summary>
  internal required string Title { get; init; }

  /// <summary>How many fight LIVES were selected. Two lives of the same NPC are two entries.</summary>
  internal required int FightCount { get; init; }

  /// <summary>The selected lives, in log order — "Warchon Antonia Bayle (2 lives)" collapses nothing.</summary>
  internal required IReadOnlyList<RaidReportFight> Fights { get; init; }

  /// <summary>Log-time envelope of the selection (dotnet seconds). Covers quiet time between lives.</summary>
  internal double FromTime { get; init; }

  internal double ToTime { get; init; }

  /// <summary>Seconds actually fought: the union of the selected windows, never the envelope.</summary>
  internal double CombatSeconds { get; init; }

  /// <summary>Inclusion settings used to build the report, grouped by summary.</summary>
  internal required IReadOnlyList<RaidReportFilterGroup> FilterGroups { get; init; }

  internal bool HasExclusions => FilterGroups.Any(group => group.Entries.Any(entry => !entry.Included));

  internal required RaidSummarySection Damage { get; init; }

  internal RaidSummarySection? GroupView { get; init; }

  internal required RaidSummarySection Healing { get; init; }

  internal required RaidSummarySection Tanking { get; init; }

  /// <summary>Spell counts grouped by the class each actor was at when the spell happened.</summary>
  internal required IReadOnlyList<RaidSpellClassGroup> SpellClasses { get; init; }

  /// <summary>One entry per player-side participant, in damage order then name.</summary>
  internal required IReadOnlyList<RaidPlayerReport> Players { get; init; }

  internal IReadOnlyList<RaidReportDeath> Deaths { get; init; } = [];
}

internal sealed record RaidReportFilterGroup(string Name, IReadOnlyList<RaidReportFilter> Entries);

internal readonly record struct RaidReportFilter(string Name, bool Included);

internal sealed record RaidReportFight(string Name, int Id, double BeginTime, double LastTime, long Hp = 0)
{
  internal static RaidReportFight From(DerivedFight fight) =>
    new(fight.Name, fight.Id, fight.BeginTime, fight.LastTime, fight.DamageToOwner);
}

/// <summary>A summary table and its charts.</summary>
internal sealed class RaidSummarySection
{
  internal required RaidReportLane Lane { get; init; }

  /// <summary>"Damage", "Healing", "Tanking" — the section heading.</summary>
  internal required string Title { get; init; }

  internal long GrandTotal { get; init; }

  /// <summary>Every name this lane saw, ranked by its total.</summary>
  internal required IReadOnlyList<RaidReportRow> Rows { get; init; }

  /// <summary>This lane's top-ranked chart (up to <see cref="RaidReportBuilder.ChartSeriesLimit"/> names). Null when the lane has nothing to plot.</summary>
  internal RaidReportChart? Chart { get; init; }

  /// <summary>
  /// The same lane summed over every name, so pull timing is readable without adding ranked lines by eye. Its total must
  /// equal the table's grand total, and the builder refuses the chart (and so the report) when it does not.
  /// </summary>
  internal RaidReportChart? RaidChart { get; init; }

  /// <summary>Why a lane is empty, or what its numbers exclude. Null when there is nothing to say.</summary>
  internal string? Note { get; init; }
}

/// <summary>One ranked row of a summary table.</summary>
internal sealed record RaidReportRow
{
  internal int Rank { get; init; }

  /// <summary>The board's own row name — "Akor" or "Akor +Pets", never a rewritten label.</summary>
  internal required string Name { get; init; }

  /// <summary>The identity of this exact board row. Display suffixes are not how report series find their rows.</summary>
  internal DamageCreditId RowId { get; init; }

  /// <summary>True when this is an aggregate combined-person row; presentation may say so, arithmetic never does.</summary>
  internal bool ShowsPets { get; init; }

  internal string? ClassName { get; init; }

  /// <summary>True when this row is a person/pet/mercenary with its own page, false for an NPC or a bucket.</summary>
  internal bool IsPlayer { get; init; }

  /// <summary>Which page this row links to, when it has one.</summary>
  internal string? PlayerKey { get; init; }

  /// <summary>The named person behind <see cref="PlayerKey"/>, already resolved without parsing the display name.</summary>
  internal string? PagePerson { get; init; }

  internal long Total { get; init; }

  /// <summary>The board's recorded combat seconds — the denominator of <see cref="Rate"/>.</summary>
  internal double Seconds { get; init; }

  /// <summary>This row's own per-second rate (DPS/HPS), by its own seconds.</summary>
  internal long Rate { get; init; }

  /// <summary>The board's scaled rate over raid time (SDPS/SHPS), not the row's own duration.</summary>
  internal long RaidRate { get; init; }

  /*
   * The board's own `% Total` column, and the only share a summary row may show. `PlayerStats.Percent` means "share of the
   * row above me" and is still 100 for a top-level row that nobody re-parented, so two names with different totals both
   * printed 100%. A summary row has nothing above it: its denominator is this lane's grand total.
   */
  internal float PercentOfRaid { get; init; }

  internal uint Hits { get; init; }

  internal long Max { get; init; }

  internal long BestSec { get; init; }

  internal int Group { get; init; }

  internal long Average { get; init; }

  internal float CritRate { get; init; }

  /// <summary>Healing rows only: the board's effective healing plus overhealing, and the share that was overhealing.</summary>
  internal long PotentialHealing { get; init; }

  internal long Overhealing { get; init; }

  internal float OverhealingRate { get; init; }

  /// <summary>Tanking rows only: healing this defender received inside the same window. Null when not measured.</summary>
  internal long? ReceivedHealing { get; init; }

  internal string? Specials { get; init; }

  /// <summary>The rows nested under this one: folded damage contributors or raid group members.</summary>
  internal IReadOnlyList<RaidReportRow> Contributors { get; init; } = [];
}

/// <summary>A chart of the lane's top ranked actors over log time.</summary>
internal sealed class RaidReportChart
{
  internal required string Title { get; init; }

  /// <summary>What a y value means: "Damage dealt per second", "Healing per second", "Damage taken per second".</summary>
  internal required string UnitWord { get; init; }

  internal double FromTime { get; init; }

  internal double ToTime { get; init; }

  /// <summary>The window each value summarizes, in log seconds (the boards' own six-second rolling window).</summary>
  internal int WindowSeconds { get; init; }

  /// <summary>True when the one series is this lane's total rather than a ranked name: drawn its own way, and never linked to a person.</summary>
  internal bool Aggregate { get; init; }

  internal required IReadOnlyList<RaidReportSeries> Series { get; init; }
}

internal sealed class RaidReportSeries
{
  internal required string Name { get; init; }

  /// <summary>The exact summary-row identity plotted here. A series is never matched to a table by stripping its label.</summary>
  internal DamageCreditId RowId { get; init; }

  /// <summary>True when this line is the aggregate combined-person row.</summary>
  internal bool ShowsPets { get; init; }

  /// <summary>The person whose page and label a combined row represents.</summary>
  internal string? PagePerson { get; init; }

  internal string? PlayerKey { get; init; }

  /// <summary>Sum of the accepted amounts behind this line, for reconciliation against the summary row.</summary>
  internal long TotalAmount { get; init; }

  internal required IReadOnlyList<RaidReportPoint> Points { get; init; }
}

/// <summary>One plotted sample: a rolling window's total and its per-second rate at a log second.</summary>
internal readonly struct RaidReportPoint(double time, long windowTotal, long perSecond, bool startsRun = false)
{
  internal double Time { get; } = time;

  internal long WindowTotal { get; } = windowTotal;

  internal long PerSecond { get; } = perSecond;

  internal bool StartsRun { get; } = startsRun;
}

/// <summary>Every cast and landing of one class group (a class, "Mercenaries", or "Unknown Class").</summary>
internal sealed class RaidSpellClassGroup
{
  /// <summary>The group heading. A player who wore two classes appears in two groups.</summary>
  internal required string ClassName { get; init; }

  /// <summary>Column order: name, then the class context this group counted for that name.</summary>
  internal required IReadOnlyList<RaidSpellColumn> Players { get; init; }

  internal required IReadOnlyList<RaidSpellRow> Casts { get; init; }

  internal required IReadOnlyList<RaidSpellRow> Received { get; init; }

  internal long CastTotal { get; init; }

  internal long ReceivedTotal { get; init; }

  internal long InterruptedTotal { get; init; }
}

internal sealed record RaidSpellColumn(string Name, string? ClassName);

/// <summary>One spell row of a class matrix: a family, its totals, and the sparse per-player cells.</summary>
internal sealed class RaidSpellRow
{
  /// <summary>Spell name with the rank collapsed (the Spell Counts pane's own abbreviation).</summary>
  internal required string Spell { get; init; }

  internal long Total { get; init; }

  /// <summary>Cast rows only: how many of this spell's casts were interrupted.</summary>
  internal long Interrupted { get; init; }

  /// <summary>Cells keyed by column name. A missing key is a blank cell, not a zero — and both read as nothing.</summary>
  internal required IReadOnlyDictionary<string, uint> ByPlayer { get; init; }

  internal IReadOnlyDictionary<string, uint> InterruptedByPlayer { get; init; } = new Dictionary<string, uint>();
}

/// <summary>The four breakdowns one participant gets a page for.</summary>
internal sealed class RaidPlayerReport
{
  /// <summary>Stable report-local key used by every link to this page.</summary>
  internal required string Key { get; init; }

  internal required string Name { get; init; }

  /// <summary>The class shown on the page. Null when nothing placed this name.</summary>
  internal string? ClassName { get; init; }

  /// <summary>Every class observed inside the report's windows, so a persona switch is visible rather than hidden.</summary>
  internal required IReadOnlyList<string> ClassContexts { get; init; }

  internal long DamageDone { get; init; }

  internal long DamageTaken { get; init; }

  internal long HealingDone { get; init; }

  internal long HealingReceived { get; init; }

  /// <summary>What this participant dealt, in the damage board's own category groups.</summary>
  internal required IReadOnlyList<RaidBreakdownRow> DamageDealt { get; init; }

  /// <summary>What this participant took, in the same category groups.</summary>
  internal required IReadOnlyList<RaidBreakdownRow> DamageTakenBreakdown { get; init; }

  /// <summary>Healing this participant dealt, by spell.</summary>
  internal required IReadOnlyList<RaidBreakdownRow> HealingDoneBreakdown { get; init; }

  internal IReadOnlyList<RaidBreakdownRow> HealingDoneByTarget { get; init; } = [];

  /// <summary>Healing received, grouped by who dealt it — the "who healed me" view.</summary>
  internal required IReadOnlyList<RaidBreakdownRow> Healers { get; init; }

  /// <summary>Healing received, grouped by spell.</summary>
  internal required IReadOnlyList<RaidBreakdownRow> ReceivedSpells { get; init; }

  /// <summary>Notes worth printing on the page (an unowned pet, an unplaced name). Null when there is nothing to say.</summary>
  internal string? Note { get; init; }
}

/// <summary>One row of a player-page breakdown. A collapsed category carries its own children.</summary>
internal sealed class RaidBreakdownRow
{
  internal required string Name { get; init; }

  /// <summary>The board's type word for this row ("DD", "DoT", "Proc", a spell school, …).</summary>
  internal string? Type { get; init; }

  /// <summary>True when this row folds children into one total.</summary>
  internal bool IsGroup { get; init; }

  internal long Total { get; init; }

  internal uint Hits { get; init; }

  internal long Max { get; init; }

  internal float Percent { get; init; }

  internal required IReadOnlyList<RaidBreakdownRow> Children { get; init; }
}
