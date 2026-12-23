namespace EQLogParser;

[TestClass]
[DoNotParallelize]
public sealed class RecentCastQueryTest
{
  private const double T0 = 638_000_000_000d;
  private const string Spell = "Chokidin";

  [TestInitialize]
  public void Setup() => RecordsStore.Instance.Clear(false);

  [TestCleanup]
  public void Cleanup() => RecordsStore.Instance.Clear(false);

  [TestMethod]
  public void LandingWindowIncludesBothEndsAndExpiresWithoutAnotherCast()
  {
    AddCast("Stale", 3);
    AddCast("OldEdge", 4);
    AddCast("NewEdge", 12);
    AddCast("Future", 13);

    Assert.IsFalse(HasCast(12, "Stale"));
    Assert.IsTrue(HasCast(12, "OldEdge"));
    Assert.IsTrue(HasCast(12, "NewEdge"));
    Assert.IsFalse(HasCast(12, "Future"));
    Assert.IsFalse(HasCast(22));
  }

  [TestMethod]
  [DataRow(false)]
  [DataRow(true)]
  public void ANewerCastDoesNotMoveTheLandingWindow(bool outOfOrder)
  {
    AddCast(outOfOrder ? "Future" : "InWindow", outOfOrder ? 20 : 0);
    AddCast(outOfOrder ? "InWindow" : "Future", outOfOrder ? 0 : 20);
    AddCast("OtherFuture", 30, "Nictinus");

    Assert.IsTrue(HasCast(5, "InWindow"));
    Assert.IsFalse(HasCast(5, "Future"));
  }

  [TestMethod]
  public void OnlySelfTargetSpellsRequireTheReceiverToHaveCastThem()
  {
    AddCast("First", 0);
    AddCast("Second", 0);

    Assert.IsTrue(HasCast(0, "First", 0));
    Assert.IsTrue(HasCast(0, "Second", 0));
    Assert.IsFalse(HasCast(0, "Receiver", 0));
    Assert.IsTrue(HasCast(0, duration: 0));
  }

  [TestMethod]
  public void AnInterruptedCastCannotMatchOrHideAnEarlierUsableCast()
  {
    var older = AddCast("First", 0);
    var newer = AddCast("First", 1);
    RecordsStore.Instance.MarkInterrupted(newer);

    Assert.IsTrue(HasCast(1, "First"));
    RecordsStore.Instance.MarkInterrupted(older);
    Assert.IsFalse(HasCast(1, "First"));
    Assert.IsFalse(HasCast(1));
  }

  [TestMethod]
  public void ABackwardsAppendDoesNotHideInWindowCasts()
  {
    AddCast("InWindow", 10);
    AddCast("OutOfWindow", 0);
    AddCast("Other", 11, "Nictinus");

    Assert.IsTrue(HasCast(12, "InWindow"));
    Assert.IsFalse(HasCast(12, "OutOfWindow"));
    Assert.IsTrue(HasCast(12, "Other", spell: "Nictinus"));
  }

  [TestMethod]
  public void AnEmptyOrUnindexedSpellCannotBorrowAnotherNamesCast()
  {
    Assert.IsFalse(HasCast(0));
    AddCast("Caster", 0, "Nictinus");
    AddCast("Caster", 0, ambiguous: false);

    Assert.IsFalse(HasCast(0));
    Assert.IsTrue(HasCast(0, spell: "Nictinus"));
  }

  [TestMethod]
  public void AClearedStoreStartsWithNoHistory()
  {
    AddCast("Later", 10);
    AddCast("Earlier", 1);
    RecordsStore.Instance.Clear(false);

    Assert.IsFalse(HasCast(10));
    AddCast("New", 10);
    Assert.IsTrue(HasCast(10, "New"));
    Assert.IsFalse(HasCast(10, "Later"));
  }

  [TestMethod]
  public void PruningBoundsHistoryAndPreservesTheRecentWindow()
  {
    const int last = 400;
    for (var i = 0; i <= last; i++)
    {
      AddCast($"Caster{i}", i);
    }

    for (var i = last - 8; i <= last; i++)
    {
      Assert.IsTrue(HasCast(last, $"Caster{i}"));
    }
    Assert.IsFalse(HasCast(last, $"Caster{last - 9}"));

    // Ask wide enough to see every retained cast. A sweep may leave one quarter-horizon of older entries.
    var horizon = RecordsStore.CastHistoryHorizonS;
    for (var i = 0; i <= last; i++)
    {
      if (i >= last - horizon) Assert.IsTrue(HasCast(last, $"Caster{i}", last));
      if (i < last - 1.25 * horizon) Assert.IsFalse(HasCast(last, $"Caster{i}", last));
    }
  }

  [TestMethod]
  public void APruneKeepsOutOfOrderCastsByTimeRatherThanPosition()
  {
    AddCast("Pruned", 10);
    AddCast("Ordered", 500);
    AddCast("Unordered", 499);
    AddCast("Anchor", 505);
    Assert.IsTrue(HasCast(505, "Unordered"));

    AddCast("NextSweep", 560);
    Assert.IsTrue(HasCast(560, "Unordered", 560));
    Assert.IsFalse(HasCast(560, "Pruned", 560));
  }

  [TestMethod]
  public void ABackwardsAppendCannotRestorePrunedHistory()
  {
    AddCast("Pruned", 0);
    AddCast("Anchor", 1_000, "Nictinus");
    AddCast("Backwards", 5);
    Assert.IsFalse(HasCast(8, "Pruned"));
    Assert.IsTrue(HasCast(1_000, "Anchor", spell: "Nictinus"));
    Assert.IsFalse(HasCast(1_000));

    AddCast("InWindow", 995);
    Assert.IsTrue(HasCast(1_000, "InWindow"));
  }

  private static bool HasCast(double landing, string? caster = null, double duration = 8, string spell = Spell) =>
    RecordsStore.Instance.HasQualifyingCast(spell, caster, targetIsSelf: caster is not null, duration, T0 + landing);

  private static SpellCast AddCast(string caster, double atSeconds, string spell = Spell, bool ambiguous = true)
  {
    var cast = new SpellCast
    {
      Spell = spell,
      Caster = caster,
      SpellData = new SpellData { Name = spell, HasAmbiguity = ambiguous }
    };
    RecordsStore.Instance.Add(cast, T0 + atSeconds);
    return cast;
  }
}
