namespace EQLogParser;

[TestClass]
[DoNotParallelize]
public sealed class ReceivedSpellResolutionTest
{
  private static readonly double Begin = DateUtil.ToDotNetSeconds(new DateTime(2025, 12, 7, 21, 0, 0));
  private string _previousPlayerName = string.Empty;

  [TestInitialize]
  public void Setup()
  {
    PipelineHarness.EnsureDataStore();
    _previousPlayerName = ConfigUtil.PlayerName;
    ConfigUtil.PlayerName = "Sevenless";
    ClearStores();
  }

  [TestCleanup]
  public void Cleanup()
  {
    ClearStores();
    ConfigUtil.PlayerName = _previousPlayerName;
  }

  [TestMethod]
  public void OneRareCastNamesOnlyItsOwnNearbyLandingOnTheReceivedCountBoard()
  {
    Parse("Sevenless begins to move faster.", 0);
    Parse("Sevenless begins casting Twitching Speed.", 10);
    Parse("Sevenless begins to move faster.", 12);
    Parse("Sevenless begins to move faster.", 19);
    Parse("Sevenless begins to move faster.", 3600);

    var rows = Received();
    Assert.HasCount(4, rows);
    Assert.IsNull(rows[0].SpellData, "a later cast cannot decide an earlier landing");
    Assert.AreEqual("Twitching Speed", rows[1].SpellData?.Name);
    Assert.IsNull(rows[2].SpellData, "a quiet gap must expire the cast even if no other cast advanced the cache");
    Assert.IsNull(rows[3].SpellData);

    var raid = new PlayerStats { MinBeginTime = double.NaN, MaxBeginTime = double.NaN };
    raid.AllRanges.Add(new TimeSegment(Begin, Begin + 3600));
    var counts = SpellCountBuilder.GetSpellCounts(["Sevenless"], raid);
    var received = counts.PlayerReceivedCounts["Sevenless"];

    Assert.HasCount(2, received);
    Assert.AreEqual(1u, received[rows[1].SpellData.Id]);
    Assert.AreEqual("Hastening of Narikor", rows[0].SpellData?.Name);
    Assert.AreEqual(rows[0].SpellData.Id, rows[2].SpellData?.Id);
    Assert.AreEqual(rows[0].SpellData.Id, rows[3].SpellData?.Id);
    Assert.AreEqual(3u, received[rows[0].SpellData.Id]);
  }

  [TestMethod]
  [DataRow(8, true)]
  [DataRow(9, false)]
  public void EveryLandingUsesItsOwnEightSecondLogWindow(int secondsAfterCast, bool matches)
  {
    Parse("Sevenless begins casting Twitching Speed.", 10);
    Parse("Sevenless begins to move faster.", 10 + secondsAfterCast);

    var row = Received().Single();
    Assert.AreEqual(matches, row.SpellData?.Name == "Twitching Speed");
    if (!matches)
    {
      AssertFallback(row);
    }
  }

  [TestMethod]
  public void EveryLandingSearchesAgainAndCanChooseADifferentCast()
  {
    Parse("Sevenless begins casting Twitching Speed.", 10);
    Parse("Sevenless begins to move faster.", 12);
    Parse("Bithika begins casting Hastening of Narikor.", 30);
    Parse("Sevenless begins to move faster.", 32);
    Parse("Coas begins to move faster.", 32);

    var rows = Received();
    Assert.HasCount(3, rows);
    Assert.AreEqual("Twitching Speed", rows[0].SpellData?.Name);
    Assert.AreEqual("Hastening of Narikor", rows[1].SpellData?.Name);
    Assert.AreEqual("Hastening of Narikor", rows[2].SpellData?.Name,
      "one cast may explain multiple recipients; matching it does not spend the cast");
  }

  [TestMethod]
  public void ASelfCastCannotExplainAnotherPlayersLanding()
  {
    Parse("Sevenless begins casting Twitching Speed.", 10);
    Parse("Coas begins to move faster.", 12);

    AssertFallback(Received().Single());
  }

  [TestMethod]
  public void AnInterruptedCastCannotExplainALanding()
  {
    Parse("Sevenless begins casting Twitching Speed.", 10);
    Parse("Sevenless's Twitching Speed spell is interrupted.", 11);
    Parse("Sevenless begins to move faster.", 12);

    AssertFallback(Received().Single());
  }

  [TestMethod]
  public void AClockReversalCannotBorrowACastFromAfterTheLanding()
  {
    Parse("Sevenless begins casting Twitching Speed.", 20);
    Parse("Sevenless begins to move faster.", 19);

    AssertFallback(Received().Single());
  }

  [TestMethod]
  public void LandsOnYouUsesTheSameLogWindow()
  {
    Parse("You begin casting Twitching Speed.", 10);
    Parse("You feel your heart begin to race.", 12);
    Parse("You feel your heart begin to race.", 19);

    var rows = Received();
    Assert.HasCount(2, rows);
    Assert.AreEqual("Twitching Speed", rows[0].SpellData?.Name);
    Assert.IsTrue(rows[1].HasAmbiguity, "a shared self-landing message still needs a nearby cast");
    Assert.IsNull(rows[1].SpellData);
  }

  [TestMethod]
  public void UniqueClassSelfFallbackIsPreserved()
  {
    var previousValidator = CombatRecordLookup.IsValidClassName;
    try
    {
      CombatRecordLookup.IsValidClassName = EQDataStore.Instance.IsValidClassName;
      PlayerRegistry.Instance.SetActivePlayerClass("Sevenless", "Warrior", 2, Begin);
    }
    finally
    {
      CombatRecordLookup.IsValidClassName = previousValidator;
    }
    var fallback = new SpellData { Name = "Long Group Buff", NameAbbrv = "Long Group Buff" };
    var classSpell = new SpellData
    {
      Name = "Warrior Self Buff", NameAbbrv = "Warrior Self Buff",
      Target = (byte)SpellTarget.Self, ClassMask = (ushort)SpellClass.War
    };
    var row = new ReceivedSpell { Receiver = "Sevenless" };
    row.AddAmbiguity([fallback, classSpell]);

    Assert.IsTrue(EQDataStore.ResolveSpellAmbiguity(row, Begin + 1, out var resolved));
    Assert.AreSame(classSpell, resolved);
  }

  private static void ClearStores()
  {
    RecordsStore.Instance.Clear();
    PlayerRegistry.Instance.Clear();
    AdpsTracker.Instance.Clear();
    EQDataStore.Instance.Clear();
  }

  private static void Parse(string action, double offset)
  {
    // Landing messages store a record but Process's bool only reports the explicit-cast branch.
    CastLineParser.Process(new LineData { Action = action, BeginTime = Begin + offset });
  }

  private static List<ReceivedSpell> Received() => RecordsStore.Instance.GetSpellsDuring(Begin - 1, Begin + 4000)
    .Select(item => item.Item2).OfType<ReceivedSpell>().ToList();

  private static void AssertFallback(ReceivedSpell row)
  {
    Assert.IsNull(row.SpellData, "no matching cast means the parser must preserve the candidates");
    Assert.IsTrue(row.HasAmbiguity);
    Assert.IsTrue(EQDataStore.ResolveSpellAmbiguity(row, Begin + 4000, out var fallback));
    Assert.AreEqual("Hastening of Narikor", fallback?.Name);
    Assert.AreSame(row.Ambiguity[0], fallback, "fallback uses the normal duration/id order");
  }
}
