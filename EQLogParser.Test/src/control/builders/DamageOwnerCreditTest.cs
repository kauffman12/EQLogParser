namespace EQLogParser;

[TestClass]
public sealed class DamageOwnerCreditTest
{
  private const long Start = 63912825600;
  private const string Boss = "A training dummy";
  private const string Pet = "Fluffy";

  [TestInitialize]
  public void Setup()
  {
    PipelineHarness.EnsureDataStore();
    PlayerRegistry.Instance.Clear();
    RecordsStore.Instance.Clear(false);
  }

  [TestMethod]
  [DataRow(false, false)]
  [DataRow(true, false)]
  [DataRow(false, true)]
  public void ReturningOwnerDoesNotSpanTheInterveningRun(bool ownerless, bool excluded)
  {
    var prior = AppSettings.IsBaneDamageEnabled;
    try
    {
      AppSettings.IsBaneDamageEnabled = false;
      var capture = new Capture();
      PlayerRegistry.Instance.AddPetToPlayer(Pet, "Bob", init: true);
      capture.OwnedBy("Alice", double.NegativeInfinity, Start + 5);
      if (!ownerless) capture.OwnedBy("Bob", Start + 5, Start + 15);
      capture.OwnedBy("Alice", Start + 15, double.PositiveInfinity);
      var meter = new DamageMeterCalculation();
      capture.Hit(Pet, 0, 100);
      meter.Update(capture.Input(0));
      capture.Hit(Pet, 10, 150, excluded ? LabelTypes.Bane : LabelTypes.Melee);
      meter.Update(capture.Input(10));
      capture.Hit(Pet, 20, 200);
      var input = capture.Input(20);
      var continued = meter.Update(input);
      DamageMeterAssert.Equal(continued, new DamageMeterCalculation().Update(input));

      var aliceId = DamageCreditId.Combined("Alice");
      var middle = ownerless ? DamageCreditId.Actor(Pet) : DamageCreditId.Combined("Bob");
      var expected = new Dictionary<DamageCreditId, long> { [aliceId] = 300 };
      if (!excluded) expected[middle] = 150;
      var (board, chart) = capture.BoardAndChart();
      DamageMeterAssert.Equal(board, continued.DamageStats);
      var alice = board.Children[aliceId].Single();
      Assert.AreEqual(2d, alice.TotalSeconds);
      Assert.AreEqual(2d, alice.SubStats.Single().TotalSeconds);
      Assert.AreEqual(2d, alice.BusySeconds);
      CollectionAssert.AreEquivalent(expected.ToArray(), board.StatsList.ToDictionary(row => row.CreditRow, row => row.Total).ToArray());
      var walked = chart.Iterator.Select(point => (point.RowCredit, point.Total)).ToArray();
      CollectionAssert.AreEqual(excluded ? new[] { (aliceId, 100L), (aliceId, 200L) }
        : [(aliceId, 100L), (middle, 150L), (aliceId, 200L)], walked);

      var report = capture.Report();
      var aliceRow = report.Damage.Rows.Single(row => row.RowId == aliceId);
      Assert.AreEqual(2d, aliceRow.Seconds);
      Assert.AreEqual(150L, aliceRow.Rate);
      Assert.AreEqual(2d, report.GroupView?.Rows.Single(row => row.Group == 1).Seconds);
      CollectionAssert.AreEquivalent(expected.ToArray(), report.Damage.Chart!.Series
        .ToDictionary(line => line.RowId, line => line.TotalAmount).ToArray());
      Assert.AreEqual(StatsUtil.RateOverWholeSeconds(200, RollingWindow.Seconds), continued.DamageRdps.RateFor(aliceId));
      Assert.AreEqual(0L, continued.DamageRdps.RateFor(middle));
    }
    finally
    {
      AppSettings.IsBaneDamageEnabled = prior;
    }
  }

  [TestMethod]
  public void ADeferredChartAndReportKeepTheirRecordsCreditAndFilter()
  {
    var prior = AppSettings.IsBaneDamageEnabled;
    var newerOwner = IdentityLookup.LiveOwner;
    try
    {
      AppSettings.IsBaneDamageEnabled = true;
      PlayerRegistry.Instance.AddPetToPlayer(Pet, "Alice", init: true);
      IdentityLookup.LiveOwner = _ => "NewerTimeline";
      var capture = new Capture();
      capture.Hit(Pet, 0, 100);
      capture.Hit(Pet, 1, 50, LabelTypes.Bane);
      capture.Hit("Alice", 1, 200);
      capture.Input(1);
      var report = capture.PrepareReport();
      var builder = new DamageStatsBuilder();
      builder.EventsGenerationStatus += _ => { };
      var events = new List<DataPointEvent>();
      builder.EventsUpdateDataPoint += e => events.Add(e);
      Build(capture);

      AppSettings.IsBaneDamageEnabled = false;
      PlayerRegistry.Instance.AddPetToPlayer(Pet, "Bob", init: true);
      var replacement = new Capture();
      replacement.Hit(Pet, 0, 900);
      replacement.Input(0);
      Build(replacement);

      var alice = DamageCreditId.Combined("Alice");
      var first = events[0].Iterator.Select(point => (point.RowCredit, Owner: point.PlayerName ?? "", point.Total)).ToArray();
      CollectionAssert.AreEquivalent(new[] { (alice, "Alice", 100L), (alice, "Alice", 50L), (alice, "", 200L) }, first);
      var second = events[1].Iterator.Select(point => (point.RowCredit, point.Total)).Single();
      Assert.AreEqual((DamageCreditId.Combined("Bob"), 900L), second);
      var frozen = RaidReportBuilder.Build(new RaidReportRequest(report));
      var series = frozen!.Damage.Chart!.Series.Single();
      Assert.AreEqual(alice, series.RowId);
      Assert.AreEqual(350L, series.TotalAmount);

      void Build(Capture source)
      {
        var summary = FightSummarySource.Build(source.Fights, source.Projection.Index, source.Facts);
        var options = new GenerateStatsOptions { Source = "deferred chart test", AllRanges = summary.AllRanges };
        options.Npcs.AddRange(summary.Fights);
        builder.BuildTotalStats(options);
      }
    }
    finally
    {
      AppSettings.IsBaneDamageEnabled = prior;
      IdentityLookup.LiveOwner = newerOwner;
    }
  }

  [TestMethod]
  public void UnresolvedIntervalsJoinNamedRunsWhenFallbackAgrees()
  {
    const string possessive = "Alice`s pet";
    var capture = new Capture();
    capture.Identify(possessive, IdentityKind.Pet);
    PlayerRegistry.Instance.AddPetToPlayer(possessive, "Bob", init: true);
    var meter = new DamageMeterCalculation();
    capture.Hit(possessive, 0, 100, flags: DamageFact.FlagOwnerInLine);
    meter.Update(capture.Input(0));
    capture.Hit(possessive, 10, 150);
    meter.Update(capture.Input(10));
    capture.Hit(possessive, 20, 200, flags: DamageFact.FlagOwnerInLine);
    var input = capture.Input(20);
    var continued = meter.Update(input);
    var board = AssertBoard(capture, continued, 450, 21);
    var id = DamageCreditId.Combined("Alice");
    Assert.AreEqual(21d, board.Children[id].Single().SubStats.Single().TotalSeconds);
    Assert.AreEqual(450L, capture.Report().Damage.Chart!.Series.Single().TotalAmount);
    Assert.AreEqual(StatsUtil.RateOverWholeSeconds(200, RollingWindow.Seconds), continued.DamageRdps.RateFor(id));
    DamageMeterAssert.Equal(continued, new DamageMeterCalculation().Update(input));
  }

  [TestMethod]
  public void AReorderedTransferCanShortenCoverageAlreadyPublishedByTheMeter()
  {
    var capture = new Capture();
    capture.OwnedBy("Alice", double.NegativeInfinity, Start + 5);
    capture.OwnedBy("Bob", Start + 5, Start + 15);
    capture.OwnedBy("Alice", Start + 15, double.PositiveInfinity);
    var meter = new DamageMeterCalculation();
    capture.Hit(Pet, 0, 100);
    capture.Hit(Pet, 20, 200);
    var first = meter.Update(capture.Input(20));
    Assert.AreEqual(21d, first?.DamageStats.StatsList.Single().TotalSeconds);

    capture.Hit(Pet, 10, 150);
    var input = capture.Input(20);
    var continued = meter.Update(input);
    AssertBoard(capture, continued, 300, 2);
    DamageMeterAssert.Equal(continued, new DamageMeterCalculation().Update(input));
  }

  [TestMethod]
  public void CaseVariantsShareOneOwnerRowOnTheBoardReportAndMeter()
  {
    var capture = new Capture();
    capture.OwnedBy("ALICE", double.NegativeInfinity, Start + 5);
    capture.OwnedBy("alice", Start + 5, double.PositiveInfinity);
    var meter = new DamageMeterCalculation();
    capture.Hit(Pet, 0, 200);
    var petOnly = meter.Update(capture.Input(0));
    Assert.AreEqual(200L, petOnly?.DamageStats.StatsList.Single().Total);
    capture.Hit("Alice", 10, 100);
    capture.Hit(Pet, 10, 300);
    var input = capture.Input(10);
    var continued = meter.Update(input);
    var board = AssertBoard(capture, continued, 600, 11);
    var boardCombinedId = DamageCreditId.Combined("Alice");
    Assert.AreEqual(boardCombinedId, board.StatsList.Single().CreditRow, "the combined row knows its recipient without being reparsed");
    Assert.AreEqual(11d, board.Children[boardCombinedId].Single(row => row.Name == Pet).TotalSeconds);
    foreach (var contributor in board.Children[boardCombinedId])
      Assert.AreEqual(boardCombinedId, contributor.CreditRow, "every contribution earns the same typed recipient row");
    Assert.AreEqual(1, board.StatsList.Count);
    DamageMeterAssert.Equal(continued, new DamageMeterCalculation().Update(input));
    Assert.AreEqual(StatsUtil.RateOverWholeSeconds(400, RollingWindow.Seconds), continued?.DamageRdps.RateFor(boardCombinedId));

    var report = capture.Report();
    Assert.AreEqual("Alice +Pets", report.Damage.Rows.Single().Name);
    var combinedId = DamageCreditId.Combined("Alice");
    Assert.AreEqual(combinedId, report.Damage.Rows.Single().RowId, "case variants name one identity, not one accidental spelling");
    Assert.IsTrue(report.Damage.Rows.Single().ShowsPets);
    var line = report.Damage.Chart?.Series.Single() ?? throw new AssertFailedException("the report chart lost its only row");
    Assert.AreEqual(combinedId, line.RowId, "the chart line and summary row share the row identity before either display label is read");
    Assert.AreEqual(600L, line.TotalAmount);
    Assert.AreEqual(600L, report.Players.Single(row => row.Name == "Alice").DamageDone);
  }

  [TestMethod]
  public void ANameThatLooksCombinedDoesNotJoinTheCombinedRow()
  {
    const string literal = "Alice +Pets";
    var capture = new Capture();
    capture.Identify(literal, IdentityKind.Merc);
    capture.OwnedBy("Alice", double.NegativeInfinity, double.PositiveInfinity);
    capture.Hit(Pet, 0, 120);
    capture.Hit(literal, 1, 600);
    var input = capture.Input(1);
    var (board, chart) = capture.BoardAndChart();
    var meter = new DamageMeterCalculation().Update(input);
    var actual = capture.Report();
    var actor = DamageCreditId.Actor(literal);
    var combined = DamageCreditId.Combined("Alice");
    var expected = new[] { (actor, 600L), (combined, 120L) };
    CollectionAssert.AreEquivalent(expected, board.StatsList.Select(row => (row.CreditRow, row.Total)).ToArray());
    CollectionAssert.AreEquivalent(expected, chart.Iterator.Select(point => (point.RowCredit, point.Total)).ToArray());
    CollectionAssert.AreEquivalent(expected, actual.Damage.Chart!.Series.Select(line => (line.RowId, line.TotalAmount)).ToArray());
    Assert.AreEqual(100L, meter.DamageRdps.RateFor(actor));
    Assert.AreEqual(20L, meter.DamageRdps.RateFor(combined));
    Assert.AreEqual(600L, actual.Players.Single(page => page.Name == literal).DamageDone);
    Assert.AreEqual(120L, actual.Players.Single(page => page.Name == "Alice").DamageDone);
  }

  [TestMethod]
  public void CaseAliasOwnersShareOneRunWithoutAnOwnerSwing()
  {
    var capture = new Capture();
    capture.OwnedBy("ALICE", double.NegativeInfinity, Start + 5);
    capture.OwnedBy("alice", Start + 5, double.PositiveInfinity);
    var meter0 = new DamageMeterCalculation();
    capture.Hit(Pet, 0, 100);
    meter0.Update(capture.Input(0));
    capture.Hit(Pet, 10, 200);
    var input = capture.Input(10);
    var continued = meter0.Update(input);
    AssertBoard(capture, continued, 300, 11);
    Assert.AreEqual(1, continued?.DamageStats.StatsList.Count, "the owner never landed a hit, yet both aliases remain one row");
    Assert.IsTrue(string.Equals(continued!.DamageStats.StatsList.Single().Name, "Alice +Pets",
      StringComparison.OrdinalIgnoreCase), "case is not a second owner row");
    DamageMeterAssert.Equal(continued, new DamageMeterCalculation().Update(input));
  }

  [TestMethod]
  public void UnresolvedHitsUseTheSameNameOnlyFallbackOnBoardAndMeter()
  {
    PlayerRegistry.Instance.AddPetToPlayer(Pet, "Alice", init: true);
    var capture = new Capture();
    capture.Hit(Pet, 0, 100);
    capture.Hit(Pet, 10, 200);
    var input = capture.Input(10);
    var meter = new DamageMeterCalculation().Update(input);
    var board = AssertBoard(capture, meter, 300, 11);
    Assert.AreEqual(1, board.StatsList.Count);
    Assert.AreEqual("Alice +Pets", board.StatsList.Single().Name);
    Assert.AreEqual(DamageCreditId.Combined("Alice"), capture.Report().Damage.Chart!.Series.Single().RowId);
  }

  [TestMethod]
  public void ATimedNoOwnerAnswerDoesNotBorrowASavedOwner()
  {
    PlayerRegistry.Instance.AddPetToPlayer(Pet, "Bob", init: true);
    var capture = new Capture();
    capture.OwnedBy("Alice", Start + 100, double.PositiveInfinity);
    capture.Hit(Pet, 0, 100);
    var input = capture.Input(0);
    var meter = new DamageMeterCalculation().Update(input) ?? throw new AssertFailedException("no damage meter");
    Assert.AreEqual(Pet, meter.DamageStats.StatsList.Single().Name);
    AssertSingleBoardRow(capture, meter, Pet, 100);
  }

  [TestMethod]
  public void AnUnresolvedHitWithoutSavedOwnerCreditsItsOwnActor()
  {
    var capture = new Capture();
    capture.Hit(Pet, 0, 100);
    var input = capture.Input(0);
    var meter = new DamageMeterCalculation().Update(input) ?? throw new AssertFailedException("no damage meter");
    Assert.AreEqual(Pet, meter.DamageStats.StatsList.Single().Name);
    AssertSingleBoardRow(capture, meter, Pet, 100);
  }

  private static CombinedStats AssertBoard(Capture capture, DamageOverlayStats meter, long amount, double seconds)
  {
    var board = AssertBoardMatchesMeter(capture, meter);
    var alice = board.StatsList.Single(row => string.Equals(row.Name, "Alice +Pets", StringComparison.OrdinalIgnoreCase));
    Assert.AreEqual(amount, alice.Total);
    Assert.AreEqual(seconds, alice.TotalSeconds);
    return board;
  }

  private static CombinedStats AssertSingleBoardRow(Capture capture, DamageOverlayStats meter, string name, long amount)
  {
    var board = AssertBoardMatchesMeter(capture, meter);
    Assert.AreEqual(1, board.StatsList.Count);
    var row = board.StatsList.Single();
    Assert.AreEqual(name, row.Name);
    Assert.AreEqual(amount, row.Total);
    return board;
  }

  private static CombinedStats AssertBoardMatchesMeter(Capture capture, DamageOverlayStats meter)
  {
    var board = DerivedTotals.ForOverlay(capture.Fights, capture.Projection.Index, capture.Facts,
      Start, double.PositiveInfinity)?.DamageStats ?? throw new AssertFailedException("no damage board");
    DamageMeterAssert.Equal(board, meter.DamageStats);
    return board;
  }

  private sealed class Capture
  {
    private readonly EntityTimeline _timeline = new();
    internal readonly DamageFactTable Facts = new();
    internal readonly FightProjection.FightProjectionCache Projection = new();
    internal IReadOnlyList<DerivedFight> Fights = [];

    internal Capture()
    {
      _timeline.SetIdentity("Alice", IdentityKind.Player, RuleStrength.Certain, "test");
      _timeline.SetIdentity("Bob", IdentityKind.Player, RuleStrength.Certain, "test");
      _timeline.SetIdentity(Pet, IdentityKind.Pet, RuleStrength.Certain, "test");
      _timeline.SetIdentity(Boss, IdentityKind.Npc, RuleStrength.Certain, "test");
    }

    internal void OwnedBy(string owner, double from, double through) => _timeline.AddAffiliation(AffiliationKind.PetOfPlayer,
      Pet, from, through, ClassificationRules.PetLeaderStrength, "R5-leader:" + owner, owner);

    internal void Hit(string name, int second, int total, byte type = LabelTypes.Melee, byte flags = 0) =>
      Facts.AddFact(new DamageFact(Facts.FactCount, Start + second, Facts.InternName(name), Facts.InternName(Boss),
        total, type, flags, 0, DamageFactTable.NoSubtype));

    internal void Identify(string name, IdentityKind kind) => _timeline.SetIdentity(name, kind, RuleStrength.Certain, "test");

    internal (CombinedStats Board, DataPointEvent Chart) BoardAndChart()
    {
      var input = FightSummarySource.Build(Fights, Projection.Index, Facts);
      var builder = new DamageStatsBuilder();
      DataPointEvent? chart = null;
      builder.EventsGenerationStatus += _ => { };
      builder.EventsUpdateDataPoint += e => chart = e;
      var options = new GenerateStatsOptions { Source = "ownership fixture", AllRanges = input.AllRanges };
      options.Npcs.AddRange(input.Fights);
      builder.BuildTotalStats(options);
      return (builder.GetLastStats()?.CombinedStats ?? throw new AssertFailedException("no damage board"),
        chart ?? throw new AssertFailedException("no chart event"));
    }

    internal MeterFactInput Input(int second)
    {
      Fights = Projection.Project(Facts, _timeline);
      Assert.AreEqual(1, Fights.Count);
      return Projection.Index.CaptureMeterInput(Fights, Facts, Start, Start + second);
    }

    internal RaidReportScope PrepareReport()
    {
      var options = RaidReportOptions.Capture(0) with { DamageGroups = new Dictionary<string, int> { ["Alice"] = 1 } };
      var input = FightSummarySource.Build(Fights, Projection.Index, Facts);
      return RaidReportScope.Freeze(input, Fights.Select(RaidReportFight.From).ToArray(), options, _timeline);
    }

    internal RaidReportData Report() => RaidReportBuilder.Build(new RaidReportRequest(PrepareReport()))
      ?? throw new AssertFailedException("no raid report");
  }
}
