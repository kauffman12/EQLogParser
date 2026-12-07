using System.Windows;
using System.Windows.Controls;
using EQLogParser;

namespace EQLogParser.Wpf.Test;

/*
 * The startup contract for the derived fight list: `new FightTable()` must not throw, and its toolbar
 * handlers must distinguish "XAML is still parsing" from "the user clicked". MainWindow's own XAML constructs this
 * pane, so a constructor exception here is not a failed window - it is CreateAppError and no app at all.
 *
 * The reported crashes came in BOTH shapes, one build apart: first ShowHpChanged ran with fightShowHp itself still
 * null, then (with a sender-null guard in place) it fired again AFTER this checkbox was wired but BEFORE a column
 * declared later in the markup existed - NRE on damageColumn. Lesson: guard on the PANE's readiness, never on the
 * sender's. The dial handlers gate on _paneReady - a flag set on the constructor's LAST line - and deliberately NOT on
 * fightGrid.View: the View materializes only on the grid's Loaded pass (SfDataGrid's ItemsSource callback bails while
 * !isGridLoaded, so a constructor assignment creates none), and this pane is never arranged here - a View guard would be
 * null forever and swallow the real toggle ARealToggleAfterLoadStillReachesTheColumn throws at it. The flag IS false for
 * every synthetic pre-load firing, which is the half AXamlCheckedBoxDoesNotOverwriteASavedDialBeforeItIsRead pins.
 *
 * No test had ever CONSTRUCTED either fight table (NamesTableTest deliberately tests only its formatting seam),
 * which is how a guaranteed startup crash crossed a whole batch of commits.
 *
 * Theme bootstrap: this pane's XAML resolves three StaticResource keys that live in App.xaml
 * (CustomCheckBoxTemplate, TemplateToolTip, EQIconStyle). The test host has no Application and never loads App.xaml,
 * so those lookups would throw XamlParseException before the guards under test ever run. We supply minimal stubs:
 * these tests pin the CONSTRUCTION contract - field wiring order and handler sentinels - not theme fidelity.
 */
[TestClass]
public sealed class FightTableStartupTest
{
  private string _savedConfigDir = "";
  private string _tempDir = "";

  [TestInitialize]
  public void Setup()
  {
    _savedConfigDir = ConfigUtil.ConfigDir;
    _tempDir = Path.Combine(Path.GetTempPath(), "fightstartup-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(_tempDir);
    ConfigUtil.ConfigDir = _tempDir;
    PlayerRegistry.Instance.Clear();
    EnsureAppResources();
  }

  [TestCleanup]
  public void Cleanup()
  {
    PlayerRegistry.Instance.Clear();
    ConfigUtil.ConfigDir = _savedConfigDir;
    try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch (IOException) { }
  }

  // The three app-level StaticResource keys this pane's XAML needs, stubbed for the headless test host.
  // Idempotent: Application is a process singleton, so one stub pass serves every test in the run.
  private static void EnsureAppResources()
  {
    Sta.Run(() =>
    {
      _ = Application.Current ?? new Application();
      var res = Application.Current!.Resources;
      res["CustomCheckBoxTemplate"] ??= new ControlTemplate(typeof(CheckBox));
      // TemplateToolTip must be a DATA template: GridColumnBase.ToolTipTemplate is typed DataTemplate and
      // App.xaml's real one is a DataTemplate. Handing it a ControlTemplate parses fine here and detonates
      // the pane's InitializeComponent with "'ControlTemplate' is not a valid value for property 'ToolTipTemplate'".
      res["TemplateToolTip"] ??= new DataTemplate();
      // ImageAwesome derives from Image; a Style's TargetType must be the styled element or a base of it.
      res["EQIconStyle"] ??= new Style(typeof(System.Windows.Controls.Image));
    });
  }

  [TestMethod]
  public void TheTableConstructsWithoutThrowing()
  {
    // This line alone reproduces both reported crashes: it is MainWindow's own construction path for this pane,
    // run with no session and no log - the state at startup.
    FightTable? table = null;
    Sta.Run(() => table = new FightTable());
    Assert.IsNotNull(table);
  }

  [TestMethod]
  public void AXamlCheckedBoxDoesNotOverwriteASavedDialBeforeItIsRead()
  {
    // Both dials saved OFF. The XAML IsChecked="True" fires its handler mid-parse; if that synthetic toggle were
    // allowed to act, it would write ON over the stored value BEFORE the constructor reads it, and the user's
    // chosen-off boxes come up checked on every start.
    ConfigUtil.SetSetting("NpcShowInactivityBreaks", false);
    ConfigUtil.SetSetting("NpcShowHitPoints", false);

    bool breaksChecked = true;
    bool hpChecked = true;
    Sta.Run(() =>
    {
      var table = new FightTable();
      // Every DP read happens HERE: the controls belong to this thread, and touching them after Sta.Run
      // returns reads another thread's objects - an InvalidOperationException on the MTA test thread that
      // fails the test AFTER the code under test already passed.
      breaksChecked = table.fightShowBreaks.IsChecked == true;
      hpChecked = table.fightShowHp.IsChecked == true;
    });

    Assert.IsFalse(breaksChecked, "the saved OFF survived XAML's IsChecked=True");
    Assert.IsFalse(hpChecked);
  }

  [TestMethod]
  public void ARealToggleAfterLoadStillReachesTheColumn()
  {
    // The other half of the sentinel fix: absorbing synthetic pre-load firings must not swallow REAL ones.
    // Unchecking HP on a constructed pane is the user's click - the column must hide and the dial persist.
    ConfigUtil.SetSetting("NpcShowHitPoints", true);

    bool columnHidden = false;
    Sta.Run(() =>
    {
      var table = new FightTable();
      table.fightShowHp.IsChecked = false;   // the user's click
      // Same thread law as everywhere else: IsHidden is a DP, read it where it lives. ConfigUtil below is
      // plain static state and happily answers on the MTA test thread.
      columnHidden = table.damageColumn.IsHidden;
    });

    Assert.IsTrue(columnHidden, "a post-load uncheck hid the column");
    Assert.IsFalse(ConfigUtil.IfSet("NpcShowHitPoints", true), "the dial was saved");
  }

  /*
   * The "Initial Hit Time" cell holds formatted TEXT ("MMM dd HH:mm:ss"), which a grid sorting by default would order by month NAME
   * — alphabetically, and with no year in it. The pane registers a comparer so the column sorts on the row's clock; what this pins is
   * the WIRING (a comparer exists for that mapping name) and that the rows it compares are ordered by the number rather than the text:
   * these two dates sort one way by clock and the opposite way by string.
   */
  [TestMethod]
  public void TheTimeColumnSortsOnTheClockThroughARegisteredComparer()
  {
    var march = DateUtil.ToDotNetSeconds(new DateTime(2025, 3, 5, 8, 0, 0));
    var january = DateUtil.ToDotNetSeconds(new DateTime(2026, 1, 5, 8, 0, 0));

    int? byComparer = null;
    int? byText = null;
    bool registered = false;

    Sta.Run(() =>
    {
      var table = new FightTable();
      // Every DP/vendor-state read happens here, like every other test in this file.
      var installed = table.fightGrid.SortComparers.FirstOrDefault(item => item.PropertyName == nameof(DerivedFightRow.Begin));
      registered = installed is not null;

      var rows = Rows([new DerivedFight { Name = "Grul", Id = 1, BeginTime = march, LastTime = march + 30 },
        new DerivedFight { Name = "Zorb", Id = 2, BeginTime = january, LastTime = january + 30 }])
        .Where(row => !row.IsDivider).ToList();

      // x is the JANUARY row (2026), y the MARCH one (2025): the clock says March comes first, the text says January does.
      byComparer = installed?.Comparer.Compare(rows[1], rows[0]);
      byText = string.CompareOrdinal(rows[1].Begin, rows[0].Begin);
    });

    Assert.IsTrue(registered, "a sort comparer is registered for the time column");
    Assert.IsGreaterThan(0, byComparer!.Value, "the comparer puts March 2025 ahead of January 2026");
    Assert.IsLessThan(0, byText!.Value, "the printed text of those two rows would have ordered them the other way");
  }

  private static List<DerivedFightRow> Rows(IReadOnlyList<DerivedFight> fights) =>
    DerivedFightRows.Build(fights, new EntityTimeline(), 0, new DamageFactTable(8), new FightFactIndex()).Rows;
}
