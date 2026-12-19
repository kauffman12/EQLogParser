namespace EQLogParser;

[TestClass]
public sealed class RaidGroupStatsTest
{
  private const long Start = 63912825600;

  [TestMethod]
  public void DesktopGroupRecombinesCurrentMembersAndReslicedSeconds()
  {
    var scope = PeakScope();
    var (builder, full) = Desktop(scope);
    var group = new GroupEntry { Members = [.. full.StatsList] };
    StatsUtil.CalculateRaidGroup(group, full.RaidStats);
    Assert.AreEqual(1700L, group.BestSec, "combine the group in the second it peaked, not the individual peaks of 800 and 1100");
    Assert.AreEqual(3100L, group.Total);
    Assert.AreEqual(1100L, group.Max);

    var bryn = group.Members.Single(row => row.Name == "Bryn");
    group.Members.Remove(bryn);
    StatsUtil.CalculateRaidGroup(group, full.RaidStats);
    Assert.AreEqual(800L, group.BestSec, "changing group membership must discard the old peak without another build");

    var sliced = Slice(builder, scope, 1);
    group.Members = [.. sliced.StatsList];
    StatsUtil.CalculateRaidGroup(group, sliced.RaidStats);
    Assert.AreEqual(1400L, group.BestSec, "the previous peak is outside the window and the damage shield is excluded");
  }

  [TestMethod]
  public void ReportSharesTheDesktopGroupPeakAcrossFightsAndPetCredit()
  {
    var report = RaidReportBuilder.Build(new RaidReportRequest(PeakScope()))
      ?? throw new AssertFailedException("missing raid report");
    var group = report.GroupView?.Rows.Single() ?? throw new AssertFailedException("missing report group");
    Assert.AreEqual(1700L, group.BestSec, "Akira's 200 and their pet's 400 overlap Bryn's 1100 on another fight");
    Assert.AreEqual(3100L, group.Total);
    Assert.AreEqual(1100L, group.Max);
    CollectionAssert.AreEquivalent(new[] { ("Akira +Pets", 800L), ("Bryn", 1100L) },
      group.Contributors.Select(row => (row.Name, row.BestSec)).ToArray());
  }

  [TestMethod]
  public void BusyUsesTheGroupsAcceptedMarksAfterRegroupingAndReslicing()
  {
    var scope = Scope(MakeFight(1, "First target", (0, [Hit("Akira", 800), Hit("Akira`s pet", 400, owner: "Akira")]),
        (8, [Hit("Akira", 0, type: Labels.Miss)]), (30, [Hit("Akira", 100)])),
      MakeFight(2, "Second target", (0, [Hit("Bryn", 200)]), (16, [Hit("Bryn", 100)]), (24, [Hit("Bryn", 10000, type: Labels.Ds)])));
    var (builder, full) = Desktop(scope);
    var group = new GroupEntry { Members = [.. full.StatsList] };
    StatsUtil.CalculateRaidGroup(group, full.RaidStats);
    Assert.AreEqual(31d, group.TotalSeconds);
    Assert.AreEqual(18d, group.BusySeconds, "the miss connects the marks at 0 and 16, but the excluded hit cannot bridge to 30");
    Assert.AreEqual(1400L, group.BestSec, "a miss earns time but not damage; overlapping hits still count together");

    group.Members.RemoveAll(member => member.Name == "Bryn");
    StatsUtil.CalculateRaidGroup(group, full.RaidStats);
    Assert.AreEqual(10d, group.BusySeconds, "removing Bryn also removes his activity marks");

    var sliced = Slice(builder, scope, 17);
    group.Members = [.. sliced.StatsList];
    StatsUtil.CalculateRaidGroup(group, sliced.RaidStats);
    Assert.AreEqual(17d, group.TotalSeconds, "both members' ranges end at the selected window, not the original range");
    Assert.AreEqual(17d, group.BusySeconds, "the clipped window leaves only the continuous run");
  }

  [TestMethod]
  public void BusyCannotBridgeOutsideCoverageAndTheReportUsesTheSameGroupDuration()
  {
    var scope = Scope(MakeFight(1, "First target", (0, [Hit("Akira", 100)]), (1, [Hit("Akira`s pet", 100, owner: "Akira")])),
      MakeFight(2, "Second target", (10, [Hit("Bryn", 100)])));
    var (_, board) = Desktop(scope);
    var group = new GroupEntry { Members = [.. board.StatsList] };
    StatsUtil.CalculateRaidGroup(group, board.RaidStats);
    Assert.AreEqual(3d, group.TotalSeconds, "the union includes Akira +Pets at [0,1] and Bryn at [10,10]");
    Assert.AreEqual(3d, group.BusySeconds, "despite the 9-second gap, Busy cannot bridge two disjoint covered spans");
    Assert.AreEqual(100L, group.Dps);

    var report = RaidReportBuilder.Build(new RaidReportRequest(scope)) ?? throw new AssertFailedException("missing raid report");
    var exported = report.GroupView?.Rows.Single() ?? throw new AssertFailedException("missing report group");
    Assert.AreEqual(group.TotalSeconds, exported.Seconds);
    Assert.AreEqual(group.Dps, exported.Rate);
  }

  [TestMethod]
  public void ReslicingKeepsOwnerSpansSeparateAndRetainsTheOrdinaryExclusionClock()
  {
    var scope = Scope(
      MakeFight(1, "First target", (0, [Hit("Fluffy", 60, owner: "Akira")]),
        (5, [Hit("Fluffy", 5000, Labels.Ds, "Akira")])),
      MakeFight(2, "Second target", (10, [Hit("Fluffy", 120, owner: "Bryn")]),
        (15, [Hit("Fluffy", 120, owner: "Bryn")])));
    var (builder, full) = Desktop(scope);
    var akira = full.StatsList.Single(row => row.OrigName == "Akira");
    Assert.AreEqual(60L, akira.Total);
    Assert.AreEqual(6d, akira.TotalSeconds, "excluded damage still sets the coverage boundary, but not the Busy mark");
    Assert.AreEqual(1d, akira.BusySeconds);
    var sliced = Slice(builder, scope, 13);
    Assert.AreEqual(6d, sliced.StatsList.Single(row => row.OrigName == "Akira").TotalSeconds);
    Assert.AreEqual(3d, sliced.StatsList.Single(row => row.OrigName == "Bryn").TotalSeconds);
    Assert.AreEqual(3d, sliced.Children[DamageCreditId.Combined("Bryn")].Single().SubStats.Single().TotalSeconds);
  }

  private static (DamageStatsBuilder Builder, CombinedStats Stats) Desktop(RaidReportScope scope)
  {
    var builder = new DamageStatsBuilder(collectDamageSeconds: true);
    builder.EventsGenerationStatus += _ => { }; // Re-slicing is a pane request and requires a listener.
    var options = Options(scope);
    options.Npcs.AddRange(scope.Input.Fights);
    builder.BuildTotalStats(options);
    return (builder, builder.GetLastStats()?.CombinedStats ?? throw new AssertFailedException("missing damage board"));
  }

  private static CombinedStats Slice(DamageStatsBuilder builder, RaidReportScope scope, int maxSeconds)
  {
    var options = Options(scope);
    options.MaxSeconds = maxSeconds;
    builder.RebuildTotalStats(options);
    return builder.GetLastStats()?.CombinedStats ?? throw new AssertFailedException("missing re-sliced damage board");
  }

  private static GenerateStatsOptions Options(RaidReportScope scope) => new()
  {
    Scope = scope.Board,
    AllRanges = scope.Input.AllRanges,
    Source = "test raid group stats",
    CollectHitTotals = false
  };

  private static RaidReportScope PeakScope() => Scope(
    MakeFight(1, "First target", (0, [Hit("Akira", 800), Hit("Akira", 10000, type: Labels.Ds)]),
      (1, [Hit("Akira", 200), Hit("Akira`s pet", 400, owner: "Akira")])),
    MakeFight(2, "Second target", (0, [Hit("Bryn", 600)]), (1, [Hit("Bryn", 1100)])));

  private static RaidReportScope Scope(params Fight[] fights)
  {
    PipelineHarness.EnsureDataStore();
    var input = new SummaryInput(fights, new TimeRange([.. fights.Select(fight => new TimeSegment(fight.BeginTime, fight.LastTime))]))
      { Heals = [] };
    var options = new RaidReportOptions(0, default, false, false)
    {
      DamageGroups = new Dictionary<string, int> { ["Akira"] = 1, ["Bryn"] = 1 }
    };
    return RaidReportScope.Freeze(input,
      [.. input.Fights.Select(fight => new RaidReportFight(fight.Name, (int)fight.Id, fight.BeginTime, fight.LastTime))], options);
  }

  private static DamageRecord Hit(string attacker, long total, string type = Labels.Melee, string? owner = null) =>
    new() { Attacker = attacker, Total = total, Type = type, SubType = "Hits", AttackerOwner = owner, AttackerOwnerResolved = owner is not null };

  private static Fight MakeFight(int id, string name, params (int Offset, DamageRecord[] Hits)[] blocks)
  {
    var fight = new Fight
    {
      Id = id, Name = name, BeginTime = Start + blocks[0].Offset, LastTime = Start + blocks[^1].Offset,
      BeginDamageTime = Start + blocks[0].Offset, LastDamageTime = Start + blocks[^1].Offset
    };
    foreach (var (offset, hits) in blocks)
    {
      var time = Start + offset;
      var block = new ActionGroup { BeginTime = time };
      foreach (var hit in hits)
      {
        hit.Defender = name;
        block.Actions.Add(hit);
        var begin = fight.DamageSegments.TryGetValue(hit.Attacker, out var previous) ? previous.BeginTime : time;
        fight.DamageSegments[hit.Attacker] = new TimeSegment(begin, time);
      }
      fight.DamageBlocks.Add(block);
    }
    return fight;
  }
}
