using System.IO;
using System.Xml.Linq;

#nullable enable annotations

namespace EQLogParser;

/*
 * The HTML raid report's calculation half: one frozen Fight List selection in, three summaries, three charts, spell
 * counts by class, and a page per participant.
 *
 * Every assertion here is a PARITY claim rather than a golden file: the same materialized selection is handed to the
 * desktop board directly and to the report, and the two must answer with the same numbers. That is the property the
 * feature lives or dies on — an export that quietly re-implements a board drifts from it.
 */
[TestClass]
[DoNotParallelize]
public sealed class RaidReportBuilderTest
{
    private const string Fixture = "healing-board.txt";

    [TestInitialize]
    public void Setup()
    {
        PipelineHarness.EnsureDataStore();
        RecordsStore.Instance.Clear(false);
        PlayerRegistry.Instance.Clear();
    }

    [TestCleanup]
    public void Cleanup()
    {
        RecordsStore.Instance.Clear(false);
        PlayerRegistry.Instance.Clear();
    }

    // The production door, spelled out headlessly: classify, project the rows, stamp sections, materialize. A seeded
    // harness timeline is NOT classified (AGENTS.md), so every identity question here would read memory alone without
    // ClassificationRules.Apply.
    private static SummaryInput Scope(bool secondFightOnly)
    {
        var run = PipelineHarness.RunFileDerived(Path.Combine(AppContext.BaseDirectory, "mini-data", "board", Fixture));
        ClassificationRules.Apply(run.Facts, run.Timeline);

        var index = new FightFactIndex();
        var rows = FightProjection.Build(run.Facts, run.Timeline, index.OnFact);
        Sectionizer.StampGroupIds(rows);
        Assert.IsTrue(rows.Count >= 2, "the fixture should give at least two fight lives to select between");

        if (secondFightOnly)
        {
            var last = rows[^1];
            Assert.AreEqual("A stone sentinel", last.Name, "the fixture's second life is the one this test isolates");
            rows = [last];
        }

        // Same seam DeriveEngine.BuildSummaryInput drives: hidden charm pets restored, then the window's heals.
        var input = FightSummarySource.Build(CharmPetRows.WithHiddenPets(rows, rows), index, run.Facts);
        return input with { Heals = HealSummarySource.Materialize(run.HealFacts, input.AllRanges) };
    }

    private static RaidReportData Report(SummaryInput input)
    {
        var data = RaidReportBuilder.Build(new RaidReportRequest(Freeze(input), "Fixture raid"));
        Assert.IsNotNull(data, "a non-empty selection must produce a report");
        return data!;
    }

    private static RaidReportScope Freeze(SummaryInput input, RaidReportOptions? options = null) => RaidReportScope.Freeze(input,
        [.. input.Fights.Select(fight => new RaidReportFight(fight.Name, (int)fight.Id, fight.BeginTime, fight.LastTime))],
        options ?? RaidReportOptions.Capture(0));

    /*
     * The desktop board over the same input, built on a private instance so nothing here publishes to a pane. This is the
     * answer the report is required to match: same options object, same materialized selection, the builder's own event.
     */
    private static CombinedStats? Board(SummaryInput input, RaidReportLane lane)
    {
        var options = new GenerateStatsOptions
        {
            Source = "test parity",
            AllRanges = input.AllRanges,
            CollectHitTotals = false
        };
        foreach (var fight in input.Fights) options.Npcs.Add(fight);

        CombinedStats? seen = null;
        void Capture(StatsGenerationEvent e)
        {
            if (e.CombinedStats is not null) seen = e.CombinedStats;
        }

        switch (lane)
        {
            case RaidReportLane.Tanking:
            {
                var builder = new TankingStatsBuilder();
                builder.EventsGenerationStatus += Capture;
                builder.BuildTotalStats(options);
                return seen;
            }
            case RaidReportLane.Healing:
            {
                var builder = new HealingStatsBuilder();
                options.Heals = input.Heals ?? [];
                builder.EventsGenerationStatus += Capture;
                builder.BuildTotalStats(options);
                return seen;
            }
            default:
            {
                var builder = new DamageStatsBuilder();
                builder.EventsGenerationStatus += Capture;
                builder.BuildTotalStats(options);
                return seen;
            }
        }
    }

    [TestMethod]
    public void Report_MatchesTheDamageBoardForTheSameSelection()
    {
        var input = Scope(secondFightOnly: false);
        var report = Report(input);
        var board = Board(input, RaidReportLane.Damage) ?? throw new AssertFailedException("board produced nothing");

        Assert.AreEqual(board.RaidStats.Total, report.Damage.GrandTotal, "the section's grand total is the board's raid total");
        Assert.AreEqual(board.StatsList.Count, report.Damage.Rows.Count, "every top-level board row reaches the report table");

        var ranked = board.StatsList.OrderByDescending(row => row.Total)
            .ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase).ToList();
        for (var i = 0; i < ranked.Count; i++)
        {
            var expected = ranked[i];
            var actual = report.Damage.Rows[i];
            Assert.AreEqual(expected.Name, actual.Name, $"row {i + 1} name");
            Assert.AreEqual(i + 1, actual.Rank, "the report ranks by total damage, not DPS");
            Assert.AreEqual(expected.Total, actual.Total, $"{expected.Name} total");
            Assert.AreEqual(expected.Dps, actual.Rate, $"{expected.Name} rate");
            Assert.AreEqual(expected.Sdps, actual.RaidRate, $"{expected.Name} SDPS");
            Assert.AreEqual(expected.Avg, actual.Average, $"{expected.Name} Av Hit");
            Assert.AreEqual(expected.BestSec, actual.BestSec, $"{expected.Name} Best Sec");
            Assert.AreEqual(expected.CritRate, actual.CritRate, $"{expected.Name} % Crit");
        }
        Assert.IsTrue(report.Damage.Rows.Any(row => row.CritRate > 0), "exercise a nonzero critical rate");
    }

    [TestMethod]
    public void Report_HigherTotalRanksFirstDespiteLowerDps()
    {
        var timeline = new EntityTimeline();
        const long start = 63912825600;
        var facts = new DamageFactTable();
        var boss = facts.InternName("Raid Target");
        timeline.SetIdentity("Raid Target", IdentityKind.Npc, RuleStrength.Certain, "test");
        timeline.SetIdentity("Sustained", IdentityKind.Player, RuleStrength.Certain, "test");
        timeline.SetIdentity("Burst", IdentityKind.Player, RuleStrength.Certain, "test");
        var sustained = facts.InternName("Sustained");
        facts.AddFact(new DamageFact(0, start, sustained, boss, 500, LabelTypes.Melee, 0, 0, DamageFactTable.NoSubtype));
        facts.AddFact(new DamageFact(1, start + 4, facts.InternName("Burst"), boss, 600, LabelTypes.Melee, 0, 0, DamageFactTable.NoSubtype));
        facts.AddFact(new DamageFact(2, start + 9, sustained, boss, 500, LabelTypes.Melee, 0, 0, DamageFactTable.NoSubtype));

        var index = new FightFactIndex(timeline);
        var fights = FightProjection.Build(facts, timeline, index.OnFact);
        var damage = Report(FightSummarySource.Build(fights, index, facts)).Damage;
        Assert.AreEqual(1600L, damage.GrandTotal);
        CollectionAssert.AreEqual(new[] { (1, "Sustained", 1000L), (2, "Burst", 600L) },
            damage.Rows.Select(row => (row.Rank, row.Name, row.Total)).ToArray());
    }

    [TestMethod]
    public void Report_MatchesTheHealingAndTankingBoards()
    {
        var input = Scope(secondFightOnly: false);
        var report = Report(input);

        var healing = Board(input, RaidReportLane.Healing) ?? throw new AssertFailedException("healing board produced nothing");
        Assert.AreEqual(healing.RaidStats.Total, report.Healing.GrandTotal, "healing grand total");
        CollectionAssert.AreEqual(healing.StatsList.Select(row => (row.Total, row.Dps, row.Sdps, row.TotalSeconds)).ToList(),
            report.Healing.Rows.Select(row => (row.Total, row.Rate, row.RaidRate, row.Seconds)).ToList(),
            "Healing, HPS, SHPS and Sec in board order");

        CollectionAssert.AreEqual(healing.StatsList.Select(row => (row.Extra, row.ExtraRate, row.Potential, row.Avg, row.CritRate)).ToList(),
            report.Healing.Rows.Select(row => (row.Overhealing, row.OverhealingRate, row.PotentialHealing, row.Average, row.CritRate)).ToList(),
            "overhealing, potential, average and critical rate use the healing board's values");
        Assert.IsTrue(report.Healing.Rows.Any(row => row.Overhealing > 0), "exercise a heal that exceeds missing health");

        var tanking = Board(input, RaidReportLane.Tanking) ?? throw new AssertFailedException("tanking board produced nothing");
        Assert.AreEqual(tanking.RaidStats.Total, report.Tanking.GrandTotal, "tanking grand total");
        CollectionAssert.AreEqual(tanking.StatsList.Select(row => (row.Total, row.Dps, row.Sdps, row.TotalSeconds, row.Avg, row.BestSec)).ToList(),
            report.Tanking.Rows.Select(row => (row.Total, row.Rate, row.RaidRate, row.Seconds, row.Average, row.BestSec)).ToList(),
            "Damage, DPS, SDPS, Sec, Av Hit and Best Sec in board order");
    }

    [TestMethod]
    public void Report_GroupsFreezeRosterAndOverridesAndUnionMemberTime()
    {
        var input = Scope(secondFightOnly: false);
        var roster = new WhoRosterRecord { Players = { ["Akira"] = 2, ["Bryn"] = 4 } };
        var manual = new Dictionary<string, int> { ["bryn"] = 2 };
        var options = RaidReportOptions.Capture(0) with { DamageGroups = RaidReportOptions.CopyGroups(roster, manual) };
        var scope = Freeze(input, options);
        roster.Players["Akira"] = 10;
        manual["bryn"] = 0;
        var report = RaidReportBuilder.Build(new RaidReportRequest(scope)) ?? throw new AssertFailedException("empty report");
        var view = report.GroupView ?? throw new AssertFailedException("no group view for assigned players");
        var row = view.Rows.Single();
        Assert.AreEqual("Raid Group 2", row.Name);
        CollectionAssert.AreEquivalent(new[] { "Akira +Pets", "Bryn" }, row.Contributors.Select(member => member.Name).ToArray());
        Assert.IsTrue(report.Damage.Rows.All(member => member.Group == 2));
        Assert.IsTrue(row.Contributors.All(member => member.Contributors.Count == 0), "the group lists each player, not their pets a second time");
        Assert.AreEqual(report.Damage.GrandTotal, row.Total);
        Assert.IsTrue(row.Seconds < row.Contributors.Sum(member => member.Seconds), "overlapping players don't add extra group seconds");
        Assert.AreEqual(StatsUtil.RatePerSecond(row.Total, row.Seconds), row.Rate);
        Assert.AreEqual(2000L, row.BestSec, "this fixture's members peak in different seconds, so their peaks do not add");
    }

    [TestMethod]
    public void Report_GroupViewKeepsUnassignedDamageWithoutInventingARoster()
    {
        var input = Scope(secondFightOnly: false);
        Assert.IsNull(Report(input).GroupView);
        var options = RaidReportOptions.Capture(0) with
        {
            DamageGroups = RaidReportOptions.CopyGroups(null, new Dictionary<string, int> { ["Akira"] = 3 })
        };
        var report = RaidReportBuilder.Build(new RaidReportRequest(Freeze(input, options))) ?? throw new AssertFailedException("empty report");
        var view = report.GroupView ?? throw new AssertFailedException("no view for a manual group");
        Assert.AreEqual(report.Damage.GrandTotal, view.Rows.Sum(group => group.Total));
        Assert.AreEqual("Bryn", view.Rows.Single(group => group.Name == "Unassigned Group").Contributors.Single().Name);
    }

    /*
     * The report's `% Total` column is this row's share of the lane total. `PlayerStats.Percent` is
     * parent-relative and reads 100 for a top-level row, so using it made every name on the board look like the whole.
     * Pinned against the board rather than a golden number, because the report may not re-implement the arithmetic.
     */
    [TestMethod]
    public void Report_PercentIsTheShareOfTheLaneTotal()
    {
        var input = Scope(secondFightOnly: false);
        var report = Report(input);
        var board = Board(input, RaidReportLane.Damage) ?? throw new AssertFailedException("board produced nothing");

        Assert.IsTrue(report.Damage.Rows.Count >= 2, "the fixture needs two names to disagree about their share");

        foreach (var row in report.Damage.Rows)
        {
            var expected = board.StatsList.First(item => item.Name == row.Name);
            Assert.AreEqual(expected.PercentOfRaid, row.PercentOfRaid, $"{row.Name} share of the lane total");
        }

        Assert.AreNotEqual(100f, report.Damage.Rows[1].PercentOfRaid, "a second name with less damage may not also hold everything");
        Assert.IsTrue(Math.Abs(report.Damage.Rows.Sum(row => row.PercentOfRaid) - 100f) < 2f,
            "the shares of a total add up to that total, within two-decimal rounding");
    }

    /*
     * The scope claim the whole feature rests on: exporting ONE fight life must not quote the other one. The fixture's
     * first pull is a training dummy and its second is a stone sentinel, so a leak is visible by name.
     */
    [TestMethod]
    public void Report_OneSelectedLife_ExcludesTheUnselectedPull()
    {
        var scoped = Report(Scope(secondFightOnly: true));

        Assert.AreEqual(1, scoped.FightCount, "one life selected");
        Assert.AreEqual("A stone sentinel", scoped.Fights[0].Name);
        Assert.IsTrue(scoped.Damage.Rows.Count > 0, "the selected life has damage to report");

        foreach (var row in scoped.Tanking.Rows)
        {
            Assert.IsFalse(row.Name.Contains("training dummy", StringComparison.OrdinalIgnoreCase),
                $"an unselected NPC opened a tanking row: {row.Name}");
        }

        // Healing rides the selection's window, not its fight ids: the first pull's heals sit outside it.
        var totalHealing = scoped.Healing.Rows.Sum(row => row.Total);
        var fullReport = Report(Scope(secondFightOnly: false));
        Assert.IsTrue(totalHealing < fullReport.Healing.Rows.Sum(row => row.Total),
            "a one-life report must not carry the whole capture's healing");
    }

    [TestMethod]
    public void Report_PlayerPages_CoverHealersTanksAndRecipients()
    {
        var input = Scope(secondFightOnly: false);
        var report = Report(input);

        var akira = report.Players.FirstOrDefault(page => page.Name == "Akira");
        Assert.IsNotNull(akira, "the top damage dealer gets a page");
        Assert.IsTrue(akira!.DamageDone > 0, "his page carries his damage");

        /*
         * His board row is the combined `Akira +Pets` row, which accumulates totals but never spell detail: the detail lives
         * on the folded contributor rows. A page that read only the parent printed an empty breakdown for every raid member
         * with a pet, which is most of them. The contributors' sums must still equal the row above them.
         */
        Assert.IsTrue(akira.DamageDealt.Count > 0, "and the breakdown behind it");
        Assert.AreEqual(akira.DamageDone, akira.DamageDealt.Sum(row => row.Total),
            "the breakdown's contributors sum to the board row, so nothing is counted twice");

        var pair = report.Damage.Rows.Single(row => row.Name == "Akira +Pets");
        var desktop = Board(input, RaidReportLane.Damage)
            ?? throw new AssertFailedException("damage board produced nothing");
        CollectionAssert.AreEqual(desktop.Children[pair.RowId].Select(row => (row.Name, row.Total, row.Dps, row.Sdps)).ToList(),
            pair.Contributors.Select(row => (row.Name, row.Total, row.Rate, row.RaidRate)).ToList());
        CollectionAssert.AreEqual(akira.DamageDealt.Select(row => row.Name).ToList(), pair.Contributors.Select(row => row.Name).ToList(),
            "the same contributors in the same order let each child link to its own breakdown");

        var ysolde = report.Players.FirstOrDefault(page => page.Name == "Ysolde");
        Assert.IsNotNull(ysolde, "a healer gets a page even where she is not the top hitter");
        Assert.IsTrue(ysolde!.HealingDone > 0);
        Assert.IsTrue(ysolde.HealingDoneBreakdown.Count > 0, "her healing breaks down by spell");

        /*
         * Corvyn is only ever healed in this fixture — no damage dealt, no tanking row. The desktop shows that number by
         * decorating a tanking row; a report that copied the decoration would drop her entirely, which is the bug the
         * recipient index exists to prevent.
         */
        var corvyn = report.Players.FirstOrDefault(page => page.Name == "Corvyn");
        Assert.IsNotNull(corvyn, "a name with only healing received still gets a page");
        Assert.IsTrue(corvyn!.HealingReceived > 0);
        Assert.IsTrue(corvyn.Healers.Any(row => row.Name == "Ysolde"), "and says who did it");
        Assert.AreEqual(0, corvyn.DamageDone);

        var tank = report.Tanking.Rows.Single(row => row.Name == "Akira");
        Assert.AreEqual(6300L, akira.HealingReceived);
        Assert.AreEqual(akira.HealingReceived, tank.ReceivedHealing);
        Assert.AreEqual(akira.HealingReceived, akira.Healers.Sum(row => row.Total));
        Assert.AreEqual(akira.HealingReceived, akira.ReceivedSpells.Sum(row => row.Total));
        Assert.AreEqual(ysolde.HealingDone, ysolde.HealingDoneByTarget.Sum(row => row.Total));
    }

    [TestMethod]
    public void Report_Charts_DrawOneChartPerLaneAndBreakAcrossGaps()
    {
        var report = Report(Scope(secondFightOnly: false));

        foreach (var chart in new[] { report.Damage.Chart, report.Healing.Chart, report.Tanking.Chart })
        {
            Assert.IsNotNull(chart, "each lane gets its one chart");
            Assert.IsTrue(chart!.Series.Count <= RaidReportBuilder.ChartSeriesLimit, "the chart does not extend past the ranked cutoff");
            Assert.AreEqual(report.Damage.Chart!.FromTime, chart.FromTime);
            Assert.AreEqual(report.Damage.Chart!.ToTime, chart.ToTime);
            Assert.AreEqual(RollingWindow.Seconds, chart.WindowSeconds, "the boards' own six-second rolling window");

            foreach (var series in chart.Series)
            {
                Assert.IsTrue(series.Points.Count > 0);
                var previous = double.NaN;
                foreach (var point in series.Points)
                {
                    Assert.IsTrue(double.IsNaN(previous) || point.Time >= previous, "points ascend in log time");
                    previous = point.Time;
                }
            }
        }

        // The damage chart must be the damage lane's top names — not the union of every name in the report.
        var chartNames = report.Damage.Chart!.Series.Select(series => series.Name).ToList();
        var expected = report.Damage.Rows.Take(RaidReportBuilder.ChartSeriesLimit).Select(row => row.Name).ToList();
        CollectionAssert.AreEqual(expected, chartNames, "the plotted lines are the ranked rows, in rank order");
    }

    /*
     * Chart-to-table reconciliation. The line for a name is built from that lane's own accepted records, so what it
     * summed has to be what the table row says — a difference of attribution (the walk resolves an attacker to its
     * owner; the board folds the same pair) would show here rather than in a browser.
     */
    [TestMethod]
    public void Report_ChartSeries_ReconcileWithTheirSummaryRows()
    {
        var report = Report(Scope(secondFightOnly: false));

        foreach (var section in new[] { report.Damage, report.Tanking, report.Healing })
        {
            Assert.AreEqual(section.GrandTotal, section.RaidChart?.Series.Single().TotalAmount);
            foreach (var line in section.Chart!.Series)
            {
                var baseName = line.Name.EndsWith(" +Pets", StringComparison.Ordinal)
                    ? line.Name[..^" +Pets".Length] : line.Name;
                var row = section.Rows.FirstOrDefault(candidate => candidate.Name == line.Name
                    || candidate.Name == baseName || candidate.Name == baseName + " +Pets");
                Assert.IsNotNull(row, $"{line.Name} is plotted but has no table row");
                Assert.AreEqual(row!.Total, line.TotalAmount, $"{line.Name}: chart total vs table total");
            }
        }
    }

    [TestMethod]
    public void Report_SpellCounts_GroupByTheClassAtTheSpellSOwnSecond()
    {
        var input = Scope(secondFightOnly: false);
        var time = input.AllRanges.TimeSegments[0].BeginTime + 2;

        // Casts written straight into the store: the report reads the same seam the Spell Counts pane does.
        RecordsStore.Instance.Add(new SpellCast { Caster = "Ysolde", Spell = "Celestial Regeneration IX", SpellData = Spell("Celestial Regeneration IX") }, time);
        RecordsStore.Instance.Add(new SpellCast { Caster = "Marek", Spell = "Heal", SpellData = Spell("Heal") }, time + 1);
        RecordsStore.Instance.Add(new SpellCast { Caster = "Marek", Spell = "Heal", SpellData = Spell("Heal"), Interrupted = true }, time + 2);

        var report = Report(input);

        Assert.IsTrue(report.SpellClasses.Count > 0, "the class groups come from the actors, not from the spell's own class");
        foreach (var group in report.SpellClasses)
        {
            var castTotal = group.Casts.Sum(row => row.Total);
            Assert.AreEqual(group.CastTotal, castTotal, $"{group.ClassName}: casts per column vs the group total");

            foreach (var row in group.Casts)
            {
                Assert.AreEqual(row.ByPlayer.Values.Sum(count => (long)count), row.Total, $"{row.Spell}: cells vs row total");
            }
        }

        var marek = report.SpellClasses.SelectMany(group => group.Casts)
            .FirstOrDefault(row => row.Spell == "Heal");
        Assert.IsNotNull(marek, "the cast row is there");
        Assert.AreEqual(1u, marek!.ByPlayer["Marek"], "a successful cast counts; an interrupted one does not");

        var interrupted = report.SpellClasses.Sum(group => group.InterruptedTotal);
        Assert.AreEqual(1L, interrupted, "and the interrupt is reported separately rather than vanishing");
    }

    /*
     * The grouping claim itself. A cast belongs to the class its caster was wearing at the spell's OWN second, so a raider
     * who swapped personas between pulls appears in both groups with the right casts in each — and not in one group decided
     * by whoever they finished as, nor by the spell's own class ("Heal" is cast by four classes, and grouping by that would
     * put a wizard's heals under Cleric). Headless classification records no classes (AGENTS.md: class writes need the app's
     * host hook), so this test seeds the two windows it is asking about.
     */
    [TestMethod]
    public void Report_SpellCounts_APersonaSwapSplitsOneNameAcrossTwoGroups()
    {
        var input = Scope(secondFightOnly: false);
        var begin = input.AllRanges.TimeSegments[0].BeginTime;

        /*
         * Class is a HOST HOOK (`CombatRecordLookup.IsValidClassName` defaults to "nothing is a class"; App.xaml.cs wires it
         * to the spell data), so a headless test that writes class windows has to wire the door itself — and hand it back.
         */
        var classDoor = CombatRecordLookup.IsValidClassName;
        CombatRecordLookup.IsValidClassName = name => name is "Wizard" or "Cleric";
        try
        {
            // Confidence 1 is what a cast-derived class carries; a low-confidence sighting (2) would need several of
            // them before it could move a name off the class its own spells already declared.
            PlayerRegistry.Instance.SetActivePlayerClass("Marek", "Wizard", 1, begin - 60);
            PlayerRegistry.Instance.SetActivePlayerClass("Marek", "Cleric", 1, begin + 30);
        }
        finally
        {
            CombatRecordLookup.IsValidClassName = classDoor;
        }

        RecordsStore.Instance.Add(new SpellCast { Caster = "Marek", Spell = "Soul Blaze", SpellData = Spell("Soul Blaze") }, begin + 2);
        RecordsStore.Instance.Add(new SpellCast { Caster = "Marek", Spell = "Heal", SpellData = Spell("Heal") }, begin + 40);

        var report = Report(input);

        var wizard = report.SpellClasses.FirstOrDefault(group => group.ClassName == "Wizard");
        var cleric = report.SpellClasses.FirstOrDefault(group => group.ClassName == "Cleric");
        Assert.IsNotNull(wizard, "the casts from the wizard window are grouped as a wizard's");
        Assert.IsNotNull(cleric, "and the casts after the swap as a cleric's");

        Assert.IsTrue(wizard!.Casts.Any(row => row.Spell.StartsWith("Soul Blaze", StringComparison.OrdinalIgnoreCase)
            && row.ByPlayer.TryGetValue("Marek", out var count) && count == 1), "the wizard group carries the wizard cast");
        Assert.IsTrue(cleric!.Casts.Any(row => row.Spell == "Heal" && row.ByPlayer.TryGetValue("Marek", out var heals) && heals == 1),
            "and the cleric group carries the cleric one");

        Assert.IsFalse(wizard.Casts.Any(row => row.Spell == "Heal"), "no cast moves to the group the caster was not wearing then");
        Assert.IsFalse(cleric.Casts.Any(row => row.Spell.StartsWith("Soul Blaze", StringComparison.OrdinalIgnoreCase)));
    }

    /*
     * Casts and landings are two matrices, two totals and two tables on the page. Folding them is the easy mistake — a buff
     * landing reads like a buff cast — and the report would then credit every raid member with "casting" the songs and
     * procs that merely arrived on them. A successful cast, an interrupted one and a landing are three different counts.
     */
    [TestMethod]
    public void Report_SpellCounts_CastsAndLandingsStayTwoSeparateNumbers()
    {
        var input = Scope(secondFightOnly: false);
        var time = input.AllRanges.TimeSegments[0].BeginTime + 2;

        var castSpell = Spell("Heal");
        var landingSpell = Spell("Shieldwall");

        RecordsStore.Instance.Add(new SpellCast { Caster = "Marek", Spell = castSpell.Name, SpellData = castSpell }, time);
        RecordsStore.Instance.Add(new SpellCast { Caster = "Marek", Spell = castSpell.Name, SpellData = castSpell, Interrupted = true }, time + 1);
        RecordsStore.Instance.Add(new ReceivedSpell { Receiver = "Ysolde", SpellData = landingSpell }, time + 1);

        var desktop = SpellCountBuilder.GetSpellCounts(["Marek", "Ysolde"], new PlayerStats
        {
            AllRanges = input.AllRanges, MinBeginTime = double.NaN, MaxBeginTime = double.NaN
        });
        var groups = Report(input).SpellClasses;

        var castRows = groups.SelectMany(group => group.Casts).ToList();
        var castRow = castRows.Single(row => row.Spell == castSpell.NameAbbrv);
        Assert.AreEqual(desktop.PlayerCastCounts["Marek"][castSpell.Id], castRow.ByPlayer["Marek"]);
        Assert.AreEqual(desktop.PlayerInterruptedCounts["Marek"][castSpell.NameAbbrv], castRow.InterruptedByPlayer["Marek"]);
        Assert.IsFalse(castRows.Any(row => row.Spell == landingSpell.NameAbbrv), "a landing never appears as a cast");

        var receivedRows = groups.SelectMany(group => group.Received).ToList();
        var receivedRow = receivedRows.Single(row => row.Spell == landingSpell.NameAbbrv);
        Assert.AreEqual(desktop.PlayerReceivedCounts["Ysolde"][landingSpell.Id], receivedRow.ByPlayer["Ysolde"]);
        Assert.IsFalse(receivedRows.Any(row => row.Spell == castSpell.NameAbbrv), "and a cast never appears as a landing");

        Assert.AreEqual(1L, groups.Sum(group => group.CastTotal), "a completed cast is not an interruption");
        Assert.AreEqual(1L, groups.Sum(group => group.InterruptedTotal), "an interruption stays separate from the cast total");
        Assert.AreEqual(1L, groups.Sum(group => group.ReceivedTotal), "and the received total counts one landing, not two events");
    }

    [TestMethod]
    public void Report_ExpandedWindowsCountEachOccurrenceOnceAndKeepDamagingBounds()
    {
        var input = Scope(secondFightOnly: false);
        var time = input.AllRanges.TimeSegments[0].BeginTime + 15;
        var buff = new SpellData { Name = "Review Buff", NameAbbrv = "Review Buff" };
        var nuke = new SpellData { Name = "Review Nuke", NameAbbrv = "Review Nuke", Damaging = 1 };
        RecordsStore.Instance.Add(new SpellCast { Caster = "Marek", SpellData = buff }, time);
        RecordsStore.Instance.Add(new SpellCast { Caster = "Marek", SpellData = buff }, time);
        RecordsStore.Instance.Add(new SpellCast { Caster = "Marek", SpellData = nuke }, time);
        RecordsStore.Instance.Add(new ReceivedSpell { Receiver = "Ysolde", SpellData = buff }, time);
        RecordsStore.Instance.Add(new ReceivedSpell { Receiver = "Ysolde", SpellData = buff, IsWearOff = true }, time);

        var groups = Report(input).SpellClasses;
        Assert.AreEqual(2L, groups.SelectMany(group => group.Casts).Single().Total);
        Assert.AreEqual(1L, groups.SelectMany(group => group.Received).Single().Total);
    }

    [TestMethod]
    public void Report_SpellFamilyHashUsesTheSameCaseEquivalenceAsTheMatrix()
    {
        var input = Scope(secondFightOnly: false);
        var time = input.AllRanges.TimeSegments[0].BeginTime;
        var upper = new SpellData { NameAbbrv = "Test Σ" };
        var final = new SpellData { NameAbbrv = "Test ς" };
        RecordsStore.Instance.Add(new SpellCast { Caster = "Marek", SpellData = upper }, time);
        RecordsStore.Instance.Add(new SpellCast { Caster = "Marek", SpellData = final }, time);

        var row = Report(input).SpellClasses.SelectMany(group => group.Casts).Single();
        Assert.AreEqual(2L, row.Total);
    }

    [TestMethod]
    public void Report_AmbiguousSpellDoesNotReadOrWriteThePanesCachedFallback()
    {
        var input = Scope(secondFightOnly: false);
        var time = input.AllRanges.TimeSegments[0].BeginTime + 2;
        var first = new SpellData { Id = "101001", Name = "First", NameAbbrv = "First" };
        var second = new SpellData { Id = "101002", Name = "Second", NameAbbrv = "Second" };
        var landing = new ReceivedSpell { Receiver = "Ysolde" };
        landing.AddAmbiguity([first, second]);
        RecordsStore.Instance.Add(landing, time);

        Assert.AreEqual("First", Report(input).SpellClasses.SelectMany(group => group.Received).Single().Spell);
        Assert.IsNull(landing.SpellData);
        landing.SpellData = second;
        Assert.AreEqual("First", Report(input).SpellClasses.SelectMany(group => group.Received).Single().Spell);
        Assert.AreSame(second, landing.SpellData);
    }

    [TestMethod]
    public void Report_FrozenSpellsKeepStatusClassesAndAdmissionAfterTheStoresChange()
    {
        var input = Scope(secondFightOnly: false);
        var time = input.AllRanges.TimeSegments[0].BeginTime + 2;
        var spell = new SpellData { Name = "Interrupt Only", NameAbbrv = "Interrupt Only" };
        var cast = new SpellCast { Caster = "Marek", SpellData = spell, Interrupted = true };
        RecordsStore.Instance.Add(cast, time);
        var validator = CombatRecordLookup.IsValidClassName;
        CombatRecordLookup.IsValidClassName = name => name is "Wizard" or "Cleric";
        try
        {
            PlayerRegistry.Instance.SetActivePlayerClass("Marek", "Wizard", 1, time);
            var scope = Freeze(input);
            cast.Interrupted = false;
            PlayerRegistry.Instance.SetActivePlayerClass("Marek", "Cleric", 1, time);
            RecordsStore.Instance.Add(new SpellCast { Caster = "Marek", SpellData = spell }, time);
            RecordsStore.Instance.Clear(false);
            PlayerRegistry.Instance.Clear();

            var report = RaidReportBuilder.Build(new RaidReportRequest(scope));
            Assert.IsNotNull(report);
            var wizard = report.SpellClasses.Single(group => group.ClassName == "Wizard");
            var row = wizard.Casts.Single();
            Assert.AreEqual(spell.Name, row.Spell);
            Assert.AreEqual(0L, row.Total);
            Assert.AreEqual(1L, wizard.InterruptedTotal);
            Assert.AreEqual(1u, row.InterruptedByPlayer["Marek"]);
        }
        finally
        {
            CombatRecordLookup.IsValidClassName = validator;
        }
    }

    [TestMethod]
    public void Report_ChartUsesTimedPetCreditEvenWhenTheUntimedOwnerDisagrees()
    {
        var input = Scope(secondFightOnly: false);
        PlayerRegistry.Instance.AddPetToPlayer("Akira`s pet", "Bryn", init: true);
        var report = Report(input);
        var row = report.Damage.Rows.Single(row => row.Name == "Akira +Pets");
        Assert.AreEqual(6550L, row.Total);
        Assert.IsTrue(row.ShowsPets, "the owner's personal hits and pet contributions share its typed combined identity");
        var line = report.Damage.Chart?.Series.Single(line => line.RowId == row.RowId)
            ?? throw new AssertFailedException("the chart lost the row identity its summary row carries");
        Assert.AreEqual(row.Name, line.Name);
        Assert.AreEqual(row.Total, line.TotalAmount);
    }

    [TestMethod]
    [DataRow(null, false, false)]
    [DataRow(null, true, false)]
    [DataRow("Alice", true, false)]
    [DataRow(null, true, true)]
    public void DamageSurfacesKeepEachCharmHitsMaterializedOwner(string? firstOwner, bool hasRegistryOwner, bool seedOwner)
    {
        const long start = 63912825600;
        const string wolf = "A charmed wolf";
        const string target = "A training dummy";
        var facts = new DamageFactTable();
        var petId = facts.InternName(wolf);
        var targetId = facts.InternName(target);
        var timeline = new EntityTimeline();
        if (seedOwner)
        {
            PlayerRegistry.Instance.AddPetToPlayer(wolf, "Savedowner");
            RegistrySeed.Apply(timeline, facts, start, start + 20);
        }
        timeline.SetIdentity(wolf, IdentityKind.Npc, RuleStrength.Certain, "test");
        timeline.SetIdentity(target, IdentityKind.Npc, RuleStrength.Certain, "test");
        timeline.SetIdentity("Alice", IdentityKind.Player, RuleStrength.Certain, "test");
        timeline.SetIdentity("Bob", IdentityKind.Player, RuleStrength.Certain, "test");
        timeline.AddAffiliation(AffiliationKind.Friendly, wolf, start, start + 5, RuleStrength.Certain, "R9-charm", firstOwner);
        timeline.AddAffiliation(AffiliationKind.Friendly, wolf, start + 5, start + 20, RuleStrength.Certain, "R9-charm", "Bob");
        facts.AddFact(new DamageFact(0, start + 1, petId, targetId, 50, LabelTypes.Melee, 0, 0, DamageFactTable.NoSubtype));
        facts.AddFact(new DamageFact(1, start + 6, petId, targetId, 100, LabelTypes.Melee, 0, 0, DamageFactTable.NoSubtype));

        if (seedOwner)
        {
            Assert.AreEqual("Savedowner", timeline.OwnerOf(wolf, start - 1));
            Assert.AreEqual(firstOwner, timeline.OwnerOf(wolf, start + 1));
            Assert.AreEqual("Bob", timeline.OwnerOf(wolf, start + 6));
            Assert.AreEqual("Savedowner", timeline.OwnerOf(wolf, start + 20));
        }

        var index = new FightFactIndex(timeline);
        var fights = FightProjection.Build(facts, timeline, index.OnFact);
        var input = FightSummarySource.Build(fights, index, facts) with { Heals = [] };
        if (hasRegistryOwner && !seedOwner) PlayerRegistry.Instance.AddPetToPlayer(wolf, "Bob");

        var firstRow = firstOwner is null ? wolf : firstOwner + " +Pets";
        var expected = new[] { (firstRow, 50L), ("Bob +Pets", 100L) };
        var scope = RaidReportScope.Freeze(input, [.. fights.Select(RaidReportFight.From)], RaidReportOptions.Capture(0), timeline);
        var report = RaidReportBuilder.Build(new RaidReportRequest(scope)) ?? throw new AssertFailedException("no report");
        var chart = report.Damage.Chart ?? throw new AssertFailedException("no damage chart");
        var board = Board(input, RaidReportLane.Damage) ?? throw new AssertFailedException("no damage board");
        CollectionAssert.AreEquivalent(expected, report.Damage.Rows.Select(row => (row.Name, row.Total)).ToArray());
        CollectionAssert.AreEquivalent(expected, chart.Series.Select(line => (line.Name, line.TotalAmount)).ToArray());
        CollectionAssert.AreEquivalent(expected, board.StatsList.Select(row => (row.Name, row.Total)).ToArray());
        Assert.IsTrue(board.StatsList.All(row => row.TotalSeconds == 1 && row.Total == row.Dps),
            "neither a previous charmer nor an ownerless interval can lend seconds to the next owner");
        Assert.IsTrue(report.Damage.Rows.All(row => row.Seconds == 1 && row.Total == row.Rate));

        var meter = new DamageMeterCalculation().Update(index.CaptureMeterInput(fights, facts, start, start + 6));
        DamageMeterAssert.Equal(board, meter?.DamageStats);
        Assert.IsNotNull(meter);
        var firstId = firstOwner is null ? DamageCreditId.Actor(wolf) : DamageCreditId.Combined(firstOwner);
        Assert.AreEqual(StatsUtil.RateOverWholeSeconds(50, RollingWindow.Seconds), meter.DamageRdps.RateFor(firstId));
        Assert.AreEqual(StatsUtil.RateOverWholeSeconds(100, RollingWindow.Seconds), meter.DamageRdps.RateFor(DamageCreditId.Combined("Bob")));
    }

    [TestMethod]
    [DataRow(300)]
    [DataRow(0)]
    public void BothOwnersKeepTheirOwnSecondsAndThePetPageCountsBothContributions(int personal)
    {
      const long start = 63912825600;
      var facts = new DamageFactTable();
      var alice = facts.InternName("Alice");
      var pet = facts.InternName("Fluffy");
      var boss = facts.InternName("A training dummy");
      var timeline = new EntityTimeline();
      timeline.SetIdentity("Alice", IdentityKind.Player, RuleStrength.Certain, "test");
      timeline.SetIdentity("Bob", IdentityKind.Player, RuleStrength.Certain, "test");
      timeline.SetIdentity("Fluffy", IdentityKind.Pet, RuleStrength.Certain, "test");
      timeline.SetIdentity("A training dummy", IdentityKind.Npc, RuleStrength.Certain, "test");
      timeline.AddAffiliation(AffiliationKind.PetOfPlayer, "Fluffy", start, start + 5, 80, "R5-leader:Alice", "Alice");
      timeline.AddAffiliation(AffiliationKind.PetOfPlayer, "Fluffy", start + 5, start + 20, 80, "R5-leader:Bob", "Bob");
      facts.AddFact(new DamageFact(0, start, pet, boss, 60, LabelTypes.Melee, 0, 0, DamageFactTable.NoSubtype));
      if (personal > 0)
        facts.AddFact(new DamageFact(1, start, alice, boss, personal, LabelTypes.Melee, 0, 0, DamageFactTable.NoSubtype));
      var projection = new FightProjection.FightProjectionCache();
      var initial = projection.Project(facts, timeline);
      var meter = new DamageMeterCalculation();
      var first = meter.Update(projection.Index.CaptureMeterInput(initial, facts, start, start));
      Assert.AreEqual(personal + 60L, first!.DamageStats.StatsList.Single().Total);

      facts.AddFact(new DamageFact(2, start + 5, pet, boss, 120, LabelTypes.Melee, 0, 0, DamageFactTable.NoSubtype));
      facts.AddFact(new DamageFact(3, start + 5, boss, pet, 50, LabelTypes.Melee, 0, 0, DamageFactTable.NoSubtype));
      var fights = projection.Project(facts, timeline);
      Assert.IsTrue(projection.LastPassContinued);
      var index = projection.Index;
      var options = RaidReportOptions.Capture(0) with
      {
        DamageGroups = new Dictionary<string, int> { ["Alice"] = 1, ["Bob"] = 2 }
      };
      var scope = new RaidReportPreparation(fights, fights, index, facts, null, timeline, options, default).Materialize(default);
      var report = RaidReportBuilder.Build(new RaidReportRequest(scope))!;
      var board = Board(scope.Input, RaidReportLane.Damage)!;
      var expected = new[] { ("Alice +Pets", personal + 60L), ("Bob +Pets", 120L) };
      CollectionAssert.AreEquivalent(expected, board.StatsList.Select(row => (row.Name, row.Total)).ToArray());
      Assert.IsTrue(board.StatsList.All(row => row.TotalSeconds == 1 && row.BusySeconds == 1 && row.Dps == row.Total));
      Assert.IsTrue(board.ExpandedStatsList.All(row => row.SubStats.Single().TotalSeconds == 1));
      Assert.IsTrue(report.GroupView!.Rows.All(row => row.Seconds == 1 && row.Rate == row.Total));
      var page = report.Players.Single(player => player.Name == "Fluffy");
      Assert.AreEqual(50L, page.DamageTaken);
      Assert.AreEqual(180L, page.DamageDone, "a change to the owners' rankings must not decide which hit survives");
      Assert.AreEqual(180L, page.DamageDealt.Single().Children.Single().Total);
      Assert.AreEqual(60L, report.Damage.Rows.Single(row => row.Name == "Alice +Pets").Contributors
        .Single(child => child.Name == "Fluffy").Total);

      var input = index.CaptureMeterInput(fights, facts, start, start + 5);
      var both = meter.Update(input);
      DamageMeterAssert.Equal(board, new DamageMeterCalculation().Update(input)!.DamageStats);
      DamageMeterAssert.Equal(board, both!.DamageStats);
      foreach (var (name, total) in expected)
        Assert.AreEqual(StatsUtil.RateOverWholeSeconds(total, RollingWindow.Seconds), both.DamageRdps.RateFor(board.StatsList.Single(row => row.Name == name).CreditRow));
    }

    [TestMethod]
    public void Report_UsesTheFrozenHealingFilterInBothViews()
    {
        var input = Scope(secondFightOnly: false);
        var options = RaidReportOptions.Capture(0) with { SwarmHealing = false };
        var enabled = AppSettings.IsHealingSwarmPetsEnabled;
        try
        {
            var scope = Freeze(input, options);
            AppSettings.IsHealingSwarmPetsEnabled = true;
            var report = RaidReportBuilder.Build(new RaidReportRequest(scope));
            Assert.IsNotNull(report);
            var healing = report.FilterGroups.Single(group => group.Name == "Healing");
            Assert.IsFalse(healing.Entries.Single(entry => entry.Name == "Healing Swarm Pets").Included);
            Assert.IsTrue(report.HasExclusions, "the report header should flag an accounting exclusion");
            Assert.IsFalse(report.Players.Any(page => page.Name == "Akira`s pet"));
            var tolzol = report.Players.Single(page => page.Name == "Tolzol");
            Assert.IsFalse(tolzol.HealingDoneByTarget.Any(row => row.Name == "Akira`s pet"));
        }
        finally
        {
            AppSettings.IsHealingSwarmPetsEnabled = enabled;
        }
    }

    /*
     * Tied names cross the chart cutoff in table rank order, not ingest order. The raid line still sums every row.
     */
    [TestMethod]
    public void Report_TiesAtTheChartCutoffUseTheSameRankInTableAndChart()
    {
        var timeline = new EntityTimeline();
        const long start = 63912825600;
        var facts = new DamageFactTable();
        var boss = facts.InternName("Raid Target");
        timeline.SetIdentity("Raid Target", IdentityKind.Npc, RuleStrength.Certain, "test");
        // Reverse name order so the last actor ingested actually ranks first.
        for (var i = 15; i >= 0; --i)
        {
            var name = $"Raider{(char)('a' + i)}";
            timeline.SetIdentity(name, IdentityKind.Player, RuleStrength.Certain, "test");
            facts.AddFact(new DamageFact(15 - i, start, facts.InternName(name), boss, 100, LabelTypes.Melee, 0, 0,
                DamageFactTable.NoSubtype));
        }

        var index = new FightFactIndex(timeline);
        var fights = FightProjection.Build(facts, timeline, index.OnFact);
        var report = Report(FightSummarySource.Build(fights, index, facts));
        Assert.AreEqual(16, report.Damage.Rows.Count);
        Assert.AreEqual("Raidera", report.Damage.Rows[0].Name);
        Assert.AreEqual("Raiderp", report.Damage.Rows[^1].Name);
        Assert.IsNotNull(report.Damage.Chart);
        Assert.AreEqual(15, report.Damage.Chart.Series.Count);
        CollectionAssert.AreEqual(report.Damage.Rows.Take(RaidReportBuilder.ChartSeriesLimit).Select(row => row.Name).ToArray(),
            report.Damage.Chart.Series.Select(line => line.Name).ToArray());

        var raid = report.Damage.RaidChart ?? throw new AssertFailedException("the lane has damage, so it has a raid line");
        Assert.IsTrue(raid.Aggregate, "the raid total is not another ranked name");
        Assert.AreEqual(1, raid.Series.Count, "one line: the selection summed");
        Assert.AreEqual(report.Damage.GrandTotal, raid.Series[0].TotalAmount, "the raid line is every name in the table");
        Assert.IsNull(raid.Series[0].PlayerKey, "a lane total has no person to link to");
    }

    [TestMethod]
    public void Report_OverlappingAnnotationWindowsIncludeEachOccurrenceOnce()
    {
        const double start = 63912825600;
        var ranges = new TimeRange([new TimeSegment(start, start + 1), new TimeSegment(start + 10, start + 11)]);
        var store = RecordsStore.Instance;
        store.Add(new SpecialRecord { Player = "OnlyDeath", Code = "D" }, start);
        store.Add(new DeathRecord { Killed = "OnlyDeath", Message = "OnlyDeath died." }, start + 10);
        var input = new SummaryInput([], ranges);
        var timeline = new EntityTimeline();
        timeline.SetIdentity("OnlyDeath", IdentityKind.Player, RuleStrength.Certain, "test");

        var scoped = RaidReportScope.Freeze(input, [], RaidReportOptions.Capture(0), timeline);
        Assert.AreEqual("DX", scoped.Annotations.Specials["OnlyDeath"]);
        Assert.AreEqual("OnlyDeath", scoped.Annotations.Deaths.Single().Name, "no summary row is needed for a death");
    }

    [TestMethod]
    public void Report_SpecialsAndDeathContextDoNotReadTheLiveStoresAfterFreeze()
    {
        var input = Scope(secondFightOnly: false);
        var first = input.AllRanges.TimeSegments[0];
        var second = input.AllRanges.TimeSegments[^1];
        var time = first.EndTime + StatsUtil.DeathOffset;
        var special = new SpecialRecord { Player = "Akira", Code = "G" };
        var death = new DeathRecord { Killed = "Akira", Killer = "A training dummy", Message = "Akira was slain." };
        var store = RecordsStore.Instance;
        store.Add(special, first.BeginTime - StatsUtil.SpecialOffset);
        store.Add(new SpecialRecord { Player = "Akira", Code = "M" }, first.BeginTime - StatsUtil.SpecialOffset - 1);
        store.Add(death, time);
        store.Add(new DeathRecord { Killed = "Akira", Message = "An equal-second death is a separate event." }, time);
        store.Add(new DeathRecord { Killed = "A training dummy", Message = "NPC deaths do not belong here." }, time);
        store.Add(new DeathRecord { Killed = "Bryn", Message = "Out of window." }, second.EndTime + StatsUtil.DeathOffset + 1);
        var landing = new SpellData { NameAbbrv = "Test Ward" };
        store.Add(new ReceivedSpell { Receiver = "Akira", SpellData = landing }, time - 1);
        store.Add(new ReceivedSpell { Receiver = "Akira", SpellData = landing, IsWearOff = true }, time - 1);
        store.Add(new ReceivedSpell { Receiver = "Akira", SpellData = new SpellData { NameAbbrv = "Too late" } }, time + 1);

        // The capture can hold heals before the selected fights; the death window can see them, the healing board cannot.
        var healNames = new DamageFactTable();
        var heals = new HealFactTable(healNames);
        var healer = healNames.InternName("Marek");
        var target = healNames.InternName("Akira");
        heals.AddHeal(new HealFact(1, (long)(time - 21), healer, target, 50, 0, LabelTypes.Heal, 0, 0, HealFact.NoSpell));
        heals.AddHeal(new HealFact(2, (long)(time - 20), healer, target, 321, 0, LabelTypes.Heal, 0, 0, HealFact.NoSpell));
        heals.AddHeal(new HealFact(3, (long)time, healer, target, 70, 0, LabelTypes.Heal, 0, 0, HealFact.NoSpell));
        heals.AddHeal(new HealFact(4, (long)(time + 1), healer, target, 80, 0, LabelTypes.Heal, 0, 0, HealFact.NoSpell));
        var timeline = new EntityTimeline();
        timeline.SetIdentity("Akira", IdentityKind.Player, RuleStrength.Certain, "test");
        timeline.SetIdentity("A training dummy", IdentityKind.Npc, RuleStrength.Certain, "test");
        var selected = input.Fights.Select(fight => new RaidReportFight(fight.Name, (int)fight.Id, fight.BeginTime, fight.LastTime)).ToArray();
        var scoped = RaidReportScope.Freeze(input, selected, RaidReportOptions.Capture(0), timeline, healFacts: heals);
        store.Clear(false);
        special.Code = "S";
        death.Message = "Replaced";
        landing.NameAbbrv = "Replaced";

        var report = RaidReportBuilder.Build(new RaidReportRequest(scoped)) ?? throw new AssertFailedException("empty report");
        Assert.AreEqual("GXX", report.Damage.Rows.Single(row => row.Name == "Akira +Pets").Specials);
        Assert.AreEqual("GXX", report.Tanking.Rows.Single(row => row.Name == "Akira").Specials);
        CollectionAssert.AreEqual(new[] { "Akira was slain.", "An equal-second death is a separate event." },
            report.Deaths.Select(entry => entry.Message).ToArray());
        var activity = report.Deaths[0].Activity;
        CollectionAssert.AreEqual(new[] { RaidDeathEventType.Healing, RaidDeathEventType.Damage, RaidDeathEventType.Spell, RaidDeathEventType.Healing },
            activity.Select(entry => entry.Type).ToArray());
        Assert.AreEqual(321L, activity[0].Amount, "the exact start of the lead-in is included");
        Assert.AreEqual(900L, activity[1].Amount, "incoming damage from the selected fight");
        Assert.AreEqual("Test Ward", activity[2].Detail, "freeze the spell before any live change");
        Assert.AreEqual(70L, activity[3].Amount, "include the death second, but not any later second");
    }

    [TestMethod]
    public void Report_AFailedBoardCannotMasqueradeAsAnEmptyLane()
    {
        var scoped = Freeze(Scope(secondFightOnly: false));
        var broken = new RaidReportScope
        {
            Input = scoped.Input,
            Selected = scoped.Selected,
            Options = scoped.Options,
            Board = scoped.Board with { ClassAt = (_, _) => throw new InvalidOperationException("scoped build failure") },
            Spells = scoped.Spells,
            IsSpellParticipant = scoped.IsSpellParticipant
        };
        var failFast = StatsBuildTrace.FailFast;
        try
        {
            StatsBuildTrace.FailFast = false;
            var error = Assert.ThrowsExactly<InvalidOperationException>(() => RaidReportBuilder.Build(new RaidReportRequest(broken)));
            StringAssert.Contains(error.Message, "damage board failed");
        }
        finally
        {
            StatsBuildTrace.FailFast = failFast;
        }
    }

    private static SpellData Spell(string name) =>
        EQDataStore.Instance.GetSpellByName(name) ?? EQDataStore.Instance.AddUnknownSpell(name);

    [TestMethod]
    public void Report_EmptySelection_AnswerIsNull()
    {
        var scope = Freeze(new SummaryInput([], new TimeRange()) { Heals = [] });
        Assert.IsNull(RaidReportBuilder.Build(new RaidReportRequest(scope)));
    }
}
