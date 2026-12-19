namespace EQLogParser;

[TestClass]
public sealed class RaidReportSelectionTest
{
  [TestMethod]
  public void SelectionRebindsOnlyTheClickedLifeInANewerProjection()
  {
    var clicked = new DerivedFight { Name = "Boss", BeginTime = 100, LastTime = 105, Id = 1 };
    var original = new List<DerivedFight> { clicked };
    var selection = new RaidReportSelection(1, original);
    original.Clear();

    var grown = new DerivedFight { Name = "Boss", BeginTime = 100, LastTime = 110, Id = 2 };
    var other = new DerivedFight { Name = "Boss", BeginTime = 200, LastTime = 200, Id = 1 };
    var resolved = selection.Resolve(1, [grown, other], default);

    Assert.AreEqual(1, selection.Count);
    Assert.IsNotNull(resolved);
    Assert.AreSame(grown, resolved.Single());
  }

  [TestMethod]
  public void SelectionRefusesMissingHiddenOrAmbiguousLivesAndDifferentCaptures()
  {
    var first = new DerivedFight { Name = "Boss", BeginTime = 100 };
    var second = new DerivedFight { Name = "Boss", BeginTime = 200 };
    var hidden = new DerivedFight { Name = "Boss", BeginTime = 200, RaidPet = true };
    var sameKey = new DerivedFight { Name = "Boss", BeginTime = 200 };
    var selection = new RaidReportSelection(1, [first, second]);

    Assert.IsNull(selection.Resolve(1, [first], default), "a partial match cannot publish");
    Assert.IsNull(selection.Resolve(1, [first, hidden], default), "hidden custody cannot substitute for a visible life");
    Assert.IsNull(selection.Resolve(1, [first, second, sameKey], default), "do not pick an arbitrary same-second life");
    Assert.IsNull(selection.Resolve(2, [first, second], default), "identical keys in a replacement capture do not count");
    Assert.IsNotNull(selection.Resolve(1, [first, second, hidden], default), "custody does not make a visible match ambiguous");
  }
}
