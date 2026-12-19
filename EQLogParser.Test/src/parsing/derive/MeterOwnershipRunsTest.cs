namespace EQLogParser;

[TestClass]
public sealed class MeterOwnershipRunsTest
{
  private const long T0 = 63912825600;

  [TestMethod]
  public void ASharedSecondTieUsesTheSameOwnerAcrossContinuedAndMergedLives()
  {
    var filter = new MeterDamageFilter();
    var bob = new MeterDirectionSlice();
    var alice = new MeterDirectionSlice();
    var totals = new MeterDirectionTotals(false);
    var bobId = DamageCreditId.Combined("Bob");
    var aliceId = DamageCreditId.Combined("Alice");
    Add(bob, Hit(HitOwnership.Owned("Bob"), 0, 120));
    Add(bob, Hit(HitOwnership.Unresolved, 1, 300));
    AssertCredit(totals, [bob], (bobId, 420L, 70L));

    Add(alice, Hit(HitOwnership.Owned("Alice"), 0, 600));
    (DamageCreditId, long, long)[] expected = [(aliceId, 900, 150), (bobId, 120, 20)];
    AssertCredit(totals, [bob, alice], expected);
    AssertCredit(Merge([alice, bob]), [alice, bob], expected);
    AssertCredit(Merge([bob, alice]), [bob, alice], expected);
    AssertCredit(Merge([bob]), [bob], (bobId, 420L, 70L));

    void Add(MeterDirectionSlice slice, MeterHit hit)
    {
      slice.Add(hit, false, filter, T0 + 1);
      totals.AddAmounts(hit, filter);
      totals.AddBounds(slice);
    }
  }

  [TestMethod]
  public void ARejectedFallbackIsAskedOnceAndDoesNotJoinTimedNoOwnerRuns()
  {
    var slice = new MeterDirectionSlice();
    var another = new MeterDirectionSlice();
    var filter = new MeterDamageFilter();
    slice.Add(Hit(HitOwnership.KnownUnowned, 0, 60), false, filter, T0 + 20);
    slice.Add(Hit(HitOwnership.Unresolved, 10, 120), false, filter, T0 + 20);
    slice.Add(Hit(HitOwnership.KnownUnowned, 20, 180), false, filter, T0 + 20);
    another.Add(Hit(HitOwnership.Unresolved, 10, 60), false, filter, T0 + 20);
    var asks = 0;
    var stats = Merge([slice, another]).Publish("fixture", new TimeRange(), [slice, another], T0 + 20, _ =>
    {
      asks++;
      return null;
    }, out var rates);
    var row = stats.StatsList.Single();
    Assert.AreEqual(1, asks);
    Assert.AreEqual(DamageCreditId.Actor("Fluffy"), row.CreditRow);
    Assert.AreEqual(3d, row.TotalSeconds);
    Assert.AreEqual(420L, row.Total);
    Assert.AreEqual(30L, rates.RateFor(row.CreditRow));
  }

  private static MeterHit Hit(HitOwnership ownership, int offset, long amount) =>
    new("Fluffy", "A training dummy", ownership, Labels.Melee, 0, amount, T0 + offset);

  private static MeterDirectionTotals Merge(IReadOnlyList<MeterDirectionSlice> slices)
  {
    var totals = new MeterDirectionTotals(false);
    foreach (var slice in slices) totals.Merge(slice);
    return totals;
  }

  private static void AssertCredit(MeterDirectionTotals totals, IReadOnlyList<MeterDirectionSlice> slices,
    params (DamageCreditId Id, long Amount, long Rdps)[] expected)
  {
    var stats = totals.Publish("fixture", new TimeRange(), slices, T0 + 1,
      _ => throw new AssertFailedException("a named hit already supplied fallback evidence"), out var rates);
    CollectionAssert.AreEquivalent(expected, stats.StatsList
      .Select(row => (row.CreditRow, row.Total, rates.RateFor(row.CreditRow))).ToArray());
  }
}
