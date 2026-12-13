namespace EQLogParser;

[TestClass]
public sealed class RaidGroupBestSecondTest
{
  private const long Start = 63912825600;

  [TestMethod]
  public void DesktopGroupRecombinesCurrentMembersAndReslicedSeconds()
  {
    var scope = Scope();
    var builder = new DamageStatsBuilder(collectDamageSeconds: true);
    CombinedStats? board = null;
    builder.EventsGenerationStatus += e => board = e.CombinedStats;
    var options = Options();
    options.Npcs.AddRange(scope.Input.Fights);
    builder.BuildTotalStats(options);

    var full = board ?? throw new AssertFailedException("missing damage board");
    var group = new GroupEntry { Members = [.. full.StatsList] };
    StatsUtil.CalculateRaidGroup(group, full.RaidStats);
    Assert.AreEqual(1700L, group.BestSec, "combine the group in the second it peaked, not the individual peaks of 800 and 1100");
    Assert.AreEqual(3100L, group.Total);
    Assert.AreEqual(1100L, group.Max);

    var bryn = group.Members.Single(row => row.Name == "Bryn");
    group.Members.Remove(bryn);
    StatsUtil.CalculateRaidGroup(group, full.RaidStats);
    Assert.AreEqual(800L, group.BestSec, "changing group membership must discard the old peak without another build");

    var narrow = Options();
    narrow.MaxSeconds = 1;
    builder.RebuildTotalStats(narrow);
    var sliced = board ?? throw new AssertFailedException("missing re-sliced damage board");
    group.Members = [.. sliced.StatsList];
    StatsUtil.CalculateRaidGroup(group, sliced.RaidStats);
    Assert.AreEqual(1400L, group.BestSec, "the previous peak is outside the window and the damage shield is excluded");

    GenerateStatsOptions Options() => new()
    {
      Scope = scope.Board,
      AllRanges = scope.Input.AllRanges,
      Source = "test group best second",
      CollectHitTotals = false
    };
  }

  [TestMethod]
  public void ReportSharesTheDesktopGroupPeakAcrossFightsAndPetCredit()
  {
    var report = RaidReportBuilder.Build(new RaidReportRequest(Scope()))
      ?? throw new AssertFailedException("missing raid report");
    var group = report.GroupView?.Rows.Single() ?? throw new AssertFailedException("missing report group");
    Assert.AreEqual(1700L, group.BestSec, "Akira's 200 and their pet's 400 overlap Bryn's 1100 on another fight");
    Assert.AreEqual(3100L, group.Total);
    Assert.AreEqual(1100L, group.Max);
    CollectionAssert.AreEquivalent(new[] { ("Akira +Pets", 800L), ("Bryn", 1100L) },
      group.Contributors.Select(row => (row.Name, row.BestSec)).ToArray());
  }

  private static RaidReportScope Scope()
  {
    PipelineHarness.EnsureDataStore();
    var first = MakeFight(1, "First target",
      [Hit("Akira", 800), Hit("Akira", 10000, type: Labels.Ds)],
      [Hit("Akira", 200), Hit("Akira`s pet", 400, owner: "Akira")]);
    var second = MakeFight(2, "Second target", [Hit("Bryn", 600)], [Hit("Bryn", 1100)]);
    var input = new SummaryInput([first, second], new TimeRange([new TimeSegment(Start, Start + 1)])) { Heals = [] };
    var options = new RaidReportOptions(0, default, false, false)
    {
      DamageGroups = new Dictionary<string, int> { ["Akira"] = 1, ["Bryn"] = 1 }
    };
    return RaidReportScope.Freeze(input,
      [.. input.Fights.Select(fight => new RaidReportFight(fight.Name, (int)fight.Id, fight.BeginTime, fight.LastTime))], options);
  }

  private static DamageRecord Hit(string attacker, long total, string type = Labels.Melee, string? owner = null) =>
    new() { Attacker = attacker, Total = total, Type = type, SubType = "Hits", AttackerOwner = owner };

  private static Fight MakeFight(int id, string name, List<DamageRecord> first, List<DamageRecord> second)
  {
    var fight = new Fight
    {
      Id = id, Name = name, BeginTime = Start, LastTime = Start + 1, BeginDamageTime = Start, LastDamageTime = Start + 1
    };
    AddBlock(Start, first);
    AddBlock(Start + 1, second);
    return fight;

    void AddBlock(double time, List<DamageRecord> hits)
    {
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
  }
}
