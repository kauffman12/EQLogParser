namespace EQLogParser.Wpf.Test
{
  [TestClass]
  public class DerivedFightRowsTest
  {
    [TestMethod]
    [DataRow(0.0, "00:01")]
    [DataRow(45.0, "00:46")]
    [DataRow(112.0, "01:53")]
    [DataRow(162.0, "02:43")]
    [DataRow(3723.0, "01:02:04")]
    public void TheRealRowAdapterFormatsInclusiveSecondsRatherThanFuzzyWords(double elapsed, string expected)
    {
      Assert.AreEqual(expected, Row(new DerivedFight
      {
        Name = "Grul", Id = 1, BeginTime = 1_000, LastTime = 1_000 + elapsed
      }).Duration);
    }

    [TestMethod]
    [DataRow(94_468_597_757L)]
    [DataRow(0L)]
    public void HpCountsOnlyDamageReceivedByTheNpc(long received)
    {
      const long dealt = 37_302_911_541L;
      var row = Row(new DerivedFight
      {
        Name = "Grul", Id = 1, BeginTime = 1_000, LastTime = 1_090,
        DamageToOwner = received, DamageByOwner = dealt, DamageTotal = received + dealt,
      });
      Assert.AreEqual(received, row.Damage);
    }

    [TestMethod]
    public void ARowRetainsItsSourceFightForSelectionAndItsEndReason()
    {
      foreach (var end in new[] { DerivedFightEnd.Open, DerivedFightEnd.Slain, DerivedFightEnd.Charmed, DerivedFightEnd.Gap })
      {
        var fight = new DerivedFight
        {
          Name = "Grul", Id = 1, BeginTime = 1_000, LastTime = 1_090, EndReason = end,
          Dead = end is DerivedFightEnd.Slain or DerivedFightEnd.Charmed
        };
        var row = Row(fight);
        Assert.AreSame(fight, row.Fight);
        Assert.AreEqual("Grul", row.Name);
        Assert.IsFalse(row.IsDivider);
        Assert.AreEqual(end, row.Fight.EndReason);
      }
    }

    // Month names sort alphabetically; identical dates in different years also defeat any sort on the cell text.
    [TestMethod]
    public void TheTimeColumnSortsOnTheClockAndNotOnTheMonthName()
    {
      var fights = new[]
      {
        new DerivedFight { Name = "Jan Alpha", Id = 5, BeginTime = At(2028, 1, 20, 7), LastTime = At(2028, 1, 20, 7, 45) },
        new DerivedFight { Name = "Dec", Id = 1, BeginTime = At(2025, 12, 1, 9), LastTime = At(2025, 12, 1, 9, 30) },
        new DerivedFight { Name = "Mar", Id = 2, BeginTime = At(2025, 3, 4, 8), LastTime = At(2025, 3, 4, 8, 20) },
        new DerivedFight { Name = "Jan Zebra", Id = 3, BeginTime = At(2026, 1, 20, 7), LastTime = At(2026, 1, 20, 7, 45) },
        new DerivedFight { Name = "Feb", Id = 4, BeginTime = At(2025, 2, 28, 23), LastTime = At(2025, 2, 28, 23, 10) },
      };

      // Feed the row adapter out of order so sorting must move rows.
      var rows = Rows(fights).Where(row => !row.IsDivider).ToList();
      Assert.HasCount(5, rows);
      Assert.AreEqual(rows[0].Begin, rows[3].Begin, "the two January fights show the same date and time");
      rows.Sort(DerivedFightRows.CompareByBegin);

      CollectionAssert.AreEqual(new[] { "Feb", "Mar", "Dec", "Jan Zebra", "Jan Alpha" },
        rows.Select(row => row.Name).ToArray());

      var byText = rows.OrderBy(row => row.Begin, StringComparer.Ordinal).Select(row => row.Name).ToArray();
      Assert.IsFalse(byText.SequenceEqual(rows.Select(row => row.Name)),
        "the text of these rows sorts somewhere else — which is the whole reason the clock is the key");
    }

    /*
     * An inactivity divider PRINTS nothing in that column (only its label moves), so sorting on the cell would drop every divider at
     * the top with an empty string. It carries where its gap STARTS instead, which puts it back directly above the fight it splits.
     */
    [TestMethod]
    public void ADividerSortsAtItsOwnGapRatherThanWithTheEmptyCells()
    {
      var first = new DerivedFight { Name = "First", Id = 1, BeginTime = At(2025, 5, 1, 10), LastTime = At(2025, 5, 1, 10, 0, 30) };
      var second = new DerivedFight { Name = "Second", Id = 2, BeginTime = At(2025, 5, 1, 11), LastTime = At(2025, 5, 1, 11, 0, 20) };

      var rows = Rows([first, second]);
      Assert.HasCount(3, rows);
      var dividers = rows.Where(row => row.IsDivider).ToList();
      Assert.HasCount(1, dividers);
      var divider = dividers[0];
      Assert.IsEmpty(divider.Begin, "the divider's own time cell is empty — it cannot be the sort key");
      Assert.AreEqual(first.LastTime, divider.BeginSeconds, "a divider sorts at where its gap starts");

      rows.Sort(DerivedFightRows.CompareByBegin);
      CollectionAssert.AreEqual(new[] { "First", divider.Name, "Second" }, rows.Select(row => row.Name).ToArray());
      Assert.IsTrue(rows[1].IsDivider, "and the sorted list keeps it above the fight that follows the gap");
    }

    [TestMethod]
    public void ATieBreaksOnTheSameSecondIsTotalSoTwoSortsOfOneListAgree()
    {
      var at = At(2025, 5, 1, 10);
      var rows = Rows(
      [
        new DerivedFight { Name = "Zebra", Id = 1, BeginTime = at, LastTime = at + 5 },
        new DerivedFight { Name = "Alpha", Id = 2, BeginTime = at, LastTime = at + 5 },
      ]);

      rows.Sort(DerivedFightRows.CompareByBegin);
      CollectionAssert.AreEqual(new[] { "Alpha", "Zebra" }, rows.Select(row => row.Name).ToArray());
    }

    private static double At(int year, int month, int day, int hour = 0, int minute = 0, int second = 0) =>
      DateUtil.ToDotNetSeconds(new DateTime(year, month, day, hour, minute, second));

    private static List<DerivedFightRow> Rows(IReadOnlyList<DerivedFight> fights) =>
      DerivedFightRows.Build(fights, new EntityTimeline(), 0, new DamageFactTable(8), new FightFactIndex()).Rows;

    private static DerivedFightRow Row(DerivedFight fight)
    {
      var snapshot = DerivedFightRows.Build([fight], new EntityTimeline(), 0,
        new DamageFactTable(8), new FightFactIndex());
      Assert.HasCount(1, snapshot.Rows);
      return snapshot.Rows[0];
    }
  }
}
