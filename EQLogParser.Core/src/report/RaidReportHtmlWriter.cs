#nullable enable annotations

using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;

namespace EQLogParser;

/*
 * Writes the raid report as one HTML file. Three rules govern everything below.
 *
 * 1. NOTHING HERE TRUSTS LOG TEXT. Every name, spell, title and filter word came out of a log file that someone else could
 *    have edited, and this file gets e-mailed around. Data goes through `RenderContext.Text`/`Attribute` (both encode) and has
 *    no other path to the page; `RenderContext.Write` takes only markup written in this file. The one place an attribute mixes
 *    data with layout is a numeric width on a share bar, which formats a number and nothing else.
 *
 * 2. NOTHING HERE COUNTS. Numbers arrive already computed by the same summary builders the desktop boards run, so this file
 *    cannot disagree with the application. It never sums a column to print a total, re-ranks, or filters a row out of a number.
 *
 * 3. THE TABLE IS THE WORKSPACE. One board on screen at a time, opening on DPS Summary. A row with numbers behind it
 *    expands into them in a band directly below.
 *    A breakdown therefore appears exactly once per participant: the Damage row hosts what this name dealt, the Healing row
 *    hosts its healing by spell and by target, the Tanking row hosts what landed on it and who healed it, and the Players pane
 *    hosts whatever no board row of theirs could host. That partition is why there is no second copy of a person to keep in step.
 *
 *    The shell is an enhancement. With JavaScript off every pane is present in document order, each band is a native
 *    `<details>`, and the rail is ordinary links — nothing needs a script to be readable. Printing must not depend on what the
 *    operator happened to leave collapsed (a closed `<details>` is invisible to print AND to find-in-page), so beforeprint opens
 *    everything and afterprint restores the screen. Filters hide rows with the `hidden` attribute, which printing deliberately
 *    does NOT resurrect: "print this" means every pane, not every row that survived a search box.
 */
internal static class RaidReportHtmlWriter
{
  private const int NamedEncounters = 6;

  /*
   * A chart's own pixel box, and the margins the axis labels live in. `viewBox` plus width:100% means the browser scales the
   * drawing to the container at any zoom or screen size — the file has no layout engine of its own, so the chart must be
   * resolution-free or it lands wrong on somebody's monitor.
   */
  private const double ChartWidth = 640;
  private const double ChartHeight = 300;
  private const double PlotLeft = 58;
  private const double PlotRight = 12;
  private const double PlotTop = 14;
  private const double PlotBottom = 34;

  private const int InitiallyVisibleSeries = 3;
  private const int RateIntervals = 4;

  /*
   * Points per drawn series. A whole raid night is thousands of seconds; past this the browser is handed path coordinates
   * nobody can resolve at chart width, so runs get bucketed to their two extremes and edges (Reduce). Reconciliation happens
   * upstream on the builders' own per-second totals, so what follows is a display choice, never an accounting one.
   */
  private const int MaxPointsPerSeries = 600;
  private const int ChartBucketCount = MaxPointsPerSeries / 4;

  internal static void Write(TextWriter writer, RaidReportData data, CancellationToken stop = default)
  {
    ArgumentNullException.ThrowIfNull(data);
    stop.ThrowIfCancellationRequested();

    var context = new RenderContext(writer, data, stop);
    context.Write("<!DOCTYPE html>\n<html lang=\"en\" data-theme=\"light\">\n<head>\n");
    context.Write("<meta charset=\"utf-8\">\n");
    context.Write("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
    context.Write("<meta name=\"generator\" content=\"EQLogParser raid report\">\n");
    context.Write("<title>");
    context.Text(data.Title);
    context.Write(" — EQLogParser Raid Report</title>\n");
    context.Write("<style>\n");
    context.Write(RaidReportStyle.Css);
    context.Write("\n</style>\n</head>\n<body>\n");
    context.Write(IconDefs + "\n");

    ReportHeader(data, context);
    Rail(context, hasDeaths: data.Deaths.Count > 0);

    context.Write("<main>\n");
    Board(data.Damage, context, data.GroupView);
    Board(data.Healing, context);
    Board(data.Tanking, context);
    Spells(data, context);
    Fights(data, context);
    People(data, context);
    if (data.Deaths.Count > 0) DeathLog(data.Deaths, context);
    context.Write("</main>\n");

    context.Write("<script>\n");
    context.Write(Script);
    context.Write("\n</script>\n</body>\n</html>\n");
  }

  // ---------------------------------------------------------------- header and rail

  private static void ReportHeader(RaidReportData data, RenderContext context)
  {
    var writer = context.Writer;
    writer.Write("<header class=\"report\">\n<h1>");
    context.Text(data.Title);
    writer.Write("</h1><p class=\"report-meta\"><span class=\"wide-meta\">");
    context.Text(ShortClockRange(data));
    writer.Write(" · ");
    writer.Write(Count(data.FightCount, "fight", "fights"));
    writer.Write(" · </span>");
    writer.Write(Duration(data.CombatSeconds));
    writer.Write("<span class=\"wide-meta\"> in combat</span></p>\n");

    writer.Write("<details class=\"raid-details\"><summary>Raid details");
    if (data.HasExclusions) writer.Write(" <span class=\"filter-indicator\">(filters applied)</span>");
    writer.Write("</summary><div class=\"raid-facts\"><dl class=\"facts\">\n");
    Fact(context, "Selected", Count(data.FightCount, "fight", "fights"));
    Fact(context, "Log time", ClockRange(data));
    Fact(context, "Combat duration", Duration(data.CombatSeconds));
    writer.Write("</dl>\n");
    ReportFilters(data.FilterGroups, context);
    writer.Write("<p class=\"muted\">Log time as written. Figures reflect what this log observed. "
      + "Healing done and received are two views of the same events.</p>");
    writer.Write("<details class=\"help-block\"><summary>Specials legend</summary><p>");
    context.Text(SpecialsLegend);
    writer.Write("</p></details>");
    ThemeToggle(context, "phone-theme");
    writer.Write("</div></details>\n");
    ThemeToggle(context, "desktop-theme");
    writer.Write("</header>\n");
  }

  private static void ReportFilters(IReadOnlyList<RaidReportFilterGroup> groups, RenderContext context)
  {
    context.Write("<h2>Summary settings</h2>\n");
    if (groups.Count == 0)
    {
      context.Write("<p class=\"muted\">No settings reported.</p>\n");
      return;
    }

    context.Write("<div class=\"raid-settings\">\n");
    foreach (var group in groups)
    {
      context.Write("<section class=\"raid-setting-group\"><h3>");
      context.Text(group.Name);
      context.Write("</h3><dl>\n");
      foreach (var entry in group.Entries)
      {
        context.Write("<div><dt>");
        context.Text(entry.Name);
        context.Write(entry.Included ? "</dt><dd class=\"included\">" : "</dt><dd class=\"excluded\">");
        context.Write("<span aria-hidden=\"true\"></span>");
        context.Write(entry.Included ? "Included" : "Excluded");
        context.Write("</dd></div>\n");
      }
      context.Write("</dl></section>\n");
    }
    context.Write("</div>\n");
  }

  private static void ThemeToggle(RenderContext context, string placement)
  {
    context.Write("<button type=\"button\" class=\"theme-toggle ");
    context.Write(placement);
    context.Write("\" aria-pressed=\"false\" hidden>Dark mode</button>\n");
  }

  private static void Rail(RenderContext context, bool hasDeaths)
  {
    var writer = context.Writer;
    writer.Write("<nav class=\"rail\" aria-label=\"Report boards\">\n<ul>");
    RailLink(DamagePaneTitle, DamagePaneId, context);
    RailLink("Healing", HealingPaneId, context);
    RailLink("Tanking", TankingPaneId, context);
    writer.Write("</ul><ul class=\"support\" aria-label=\"Supporting views\">");
    SupportingLinks(context, hasDeaths);
    writer.Write("</ul><details class=\"more\"><summary>More</summary><ul aria-label=\"Supporting views\">");
    SupportingLinks(context, hasDeaths);
    writer.Write("</ul></details></nav>\n");
  }

  private static void SupportingLinks(RenderContext context, bool hasDeaths)
  {
    RailLink("Spell Counts", SpellPaneId, context);
    RailLink("Fight List", FightPaneId, context);
    RailLink("Players", PlayerPaneId, context);
    if (hasDeaths) RailLink("Death Log", DeathPaneId, context);
  }

  private static void RailLink(string word, string anchor, RenderContext context)
  {
    context.Write("<li><a href=\"#");
    context.Attribute(anchor);
    context.Write("\">");
    if (anchor == SpellPaneId) context.Write(Icon(SpellCountsIcon));
    context.Text(word);
    context.Write("</a></li>");
  }

  // ---------------------------------------------------------------- one lane: board, its rows, their breakdowns, its charts

  // The rail and the pane sections share these ids; breakdown anchors use the player key and group suffix.
  private const string DamagePaneId = "damage";
  private const string DamagePaneTitle = "DPS Summary";
  private const string HealingPaneId = "healing";
  private const string TankingPaneId = "tanking";
  private const string SpellPaneId = "spells";
  private const string FightPaneId = "fights";
  private const string PlayerPaneId = "players";
  private const string DeathPaneId = "deaths";
  private const string GroupPaneId = "groups";

  private readonly record struct BoardViews(string Id, string Title, bool HasGroups, bool HasCharts)
  {
    internal string ChartsId => Id + "-charts";
  }

  private static void Board(RaidSummarySection section, RenderContext context, RaidSummarySection? groups = null)
  {
    var title = section.Lane == RaidReportLane.Damage ? DamagePaneTitle : section.Title;
    var views = new BoardViews(PaneId(section), title, groups is not null, section.Chart is not null || section.RaidChart is not null);
    Lane(section, views.Id, views, context);
    if (groups is not null) Lane(groups, GroupPaneId, views, context);
    if (views.HasCharts) Charts(section, views, context);
  }

  private static void Lane(RaidSummarySection section, string anchor, BoardViews views, RenderContext context)
  {
    var writer = context.Writer;
    var groupView = anchor == GroupPaneId;
    var title = groupView ? section.Title : views.Title;
    OpenBoardPane(anchor, views.Id, title, context);

    if (section.Rows.Count == 0)
    {
      writer.Write("<p class=\"empty\">");
      context.Text(section.Note ?? "No rows for these fights.");
      writer.Write("</p>\n</section>\n");
      return;
    }

    var classes = groupView ? [] : ClassOptions(section.Rows.Select(row => row.ClassName));
    var hasClasses = groupView ? section.Rows.Any(row => row.Contributors.Any(member => member.ClassName is not null)) : classes.Count > 0;
    var columns = LaneColumns(section.Lane, hasClasses);
    writer.Write("<div class=\"board-toolbar\">");
    BoardViewSwitch(views, anchor, context);
    writer.Write("<p id=\"");
    context.Attribute(anchor + "-note");
    writer.Write("\" class=\"total\">Total ");
    context.Text(section.Lane switch
    {
      RaidReportLane.Healing => "healing",
      RaidReportLane.Tanking => "damage taken",
      _ => "damage"
    });
    writer.Write(" <strong>");
    writer.Write(Number(section.GrandTotal));
    writer.Write("</strong></p>\n");
    Tools(context, groupView ? "Find group" : "Find player", section.Rows.Count, classes, columns);
    writer.Write("</div>\n");

    writer.Write("<div class=\"summary-scroll\">\n<table class=\"board sortable summary-board\" aria-label=\"");
    context.Attribute(title);
    writer.Write("\" aria-describedby=\"");
    context.Attribute(anchor + "-note");
    writer.Write("\">\n<thead><tr>");
    foreach (var column in columns) Header(context, column.Word, column.Classes, descending: column.Field == SummaryField.Total);
    writer.Write("</tr></thead>\n<tbody>\n");

    var peakTotal = section.Lane == RaidReportLane.Healing ? 0 : Math.Max(1, section.Rows[0].Total);
    foreach (var row in section.Rows)
    {
      context.Stop.ThrowIfCancellationRequested();
      BoardRow(section.Lane, row, columns, peakTotal, context, groupView);
    }

    writer.Write("</tbody>\n</table>\n</div>\n</section>\n");
  }

  private static void OpenBoardPane(string id, string railId, string title, RenderContext context)
  {
    context.Write("<section class=\"pane\" id=\"");
    context.Attribute(id);
    if (id != railId)
    {
      context.Write("\" data-rail=\"");
      context.Attribute(railId);
    }
    context.Write("\">\n<h2 class=\"board-heading\">");
    context.Text(title);
    context.Write("</h2>\n");
  }

  private static void BoardViewSwitch(BoardViews views, string active, RenderContext context)
  {
    if (!views.HasGroups && !views.HasCharts) return;
    context.Write("<nav class=\"board-views\" aria-label=\"");
    context.Attribute(views.Title + " view");
    context.Write("\">");
    Link(views.Id, views.Id == DamagePaneId ? "Players" : "Summary");
    if (views.HasGroups) Link(GroupPaneId, "Groups");
    if (views.HasCharts) Link(views.ChartsId, "Charts");
    context.Write("</nav>");

    void Link(string id, string label)
    {
      context.Write("<a href=\"#");
      context.Attribute(id);
      context.Write(active == id ? "\" aria-current=\"true\">" : "\">");
      context.Text(label);
      context.Write("</a>");
    }
  }

  private enum SummaryField
  {
    Rank, Name, Rate, Total, Overhealing, OverhealingRate, PotentialHealing, Seconds, Class,
    Share, RaidRate, Group, Healed, Hits, Average, Max, BestSec, CritRate, Specials
  }

  private readonly record struct SummaryColumn(SummaryField Field, string Word, string Classes = "num sort", bool Optional = true);

  // Headers, cells, the picker and breakdown spans all use the same order.
  private static List<SummaryColumn> LaneColumns(RaidReportLane lane, bool hasClasses)
  {
    var (total, rate, scaled) = LaneWords(lane);
    var columns = new List<SummaryColumn>
    {
      new(SummaryField.Rank, "#", "rank sort", false),
      new(SummaryField.Name, "Name", "name sort", false)
    };
    var rateColumn = new SummaryColumn(SummaryField.Rate, rate, "rate num sort", false);
    var healing = lane == RaidReportLane.Healing;
    if (healing) columns.Add(rateColumn);
    columns.Add(new(SummaryField.Total, total, "amount num sort", false));
    if (healing)
    {
      columns.Add(new(SummaryField.Overhealing, "Over Healed"));
      columns.Add(new(SummaryField.OverhealingRate, "% Over"));
      columns.Add(new(SummaryField.PotentialHealing, "Potential Heals"));
      columns.Add(new(SummaryField.Seconds, "Sec"));
      if (hasClasses) columns.Add(new(SummaryField.Class, "Class", "class sort"));
      columns.Add(new(SummaryField.Share, "% Total"));
    }
    else
    {
      columns.Add(new(SummaryField.Share, "% Total"));
      if (hasClasses) columns.Add(new(SummaryField.Class, "Class", "class sort"));
      columns.Add(new(SummaryField.Seconds, "Sec"));
      columns.Add(rateColumn);
    }
    columns.Add(new(SummaryField.RaidRate, scaled));
    if (lane == RaidReportLane.Damage) columns.Add(new(SummaryField.Group, "Group"));
    if (lane == RaidReportLane.Tanking) columns.Add(new(SummaryField.Healed, "Healed"));
    columns.Add(new(SummaryField.Hits, healing ? "# Heals" : "# Hits"));
    columns.Add(new(SummaryField.Average, healing ? "Av Heal" : "Av Hit"));
    columns.Add(new(SummaryField.Max, healing ? "Max Heal" : "Max Hit"));
    if (!healing) columns.Add(new(SummaryField.BestSec, "Best Sec"));
    if (lane != RaidReportLane.Tanking) columns.Add(new(SummaryField.CritRate, "% Crit"));
    columns.Add(new(SummaryField.Specials, "Specials", "sort"));
    return columns;
  }

  private static void BoardRow(RaidReportLane lane, RaidReportRow row, IReadOnlyList<SummaryColumn> columns,
    long peakTotal, RenderContext context, bool groupView)
  {
    var page = context.PageOf(row.PlayerKey);
    var groups = page is null ? [] : LaneGroups(lane, page).Where(group => group.Rows.Count > 0).ToList();
    var bandId = page is not null && groups.Count > 0 ? BandId(page.Key, lane) : null;
    OpenRow(row.Name, row.ClassName, bandId, context);
    BoardCells(row, columns, peakTotal, bandId, partTarget: null, context, groupView);
    context.Write("</tr>\n");

    var hasContributors = row.Contributors.Count > 0;
    for (var i = 0; i < row.Contributors.Count; i++)
    {
      context.Stop.ThrowIfCancellationRequested();
      context.Write("<tr class=\"contributor\" id=\"");
      context.Attribute(ContributorId(row.Rank, i, groupView));
      context.Write("\">");
      var child = row.Contributors[i];
      var target = groupView ? context.DamageBandOf(child.PlayerKey)
        : bandId is not null && i < groups[0].Rows.Count && groups[0].Rows[i].Children.Count > 0
          ? ContributorBreakdownId(bandId, i) : null;
      BoardCells(child, columns, peakTotal, bandId: null, target, context, groupView);
      context.Write("</tr>\n");
    }

    if (bandId is not null && page is not null)
      DetailBand(page.Key, bandId, columns.Count, groups, context, hasContributors);
  }

  private static void BoardCells(RaidReportRow row, IReadOnlyList<SummaryColumn> columns,
    long peakTotal, string? bandId, string? partTarget, RenderContext context, bool groupView)
  {
    var writer = context.Writer;
    foreach (var column in columns)
    {
      switch (column.Field)
      {
        case SummaryField.Rank:
          if (row.Rank > 0) Cell(context, row.Rank, Number(row.Rank), "rank");
          else writer.Write("<td class=\"rank\"></td>");
          break;
        case SummaryField.Name:
          writer.Write("<td class=\"name\">");
          SummaryName(row, bandId, partTarget, context, groupView);
          writer.Write("</td>");
          break;
        case SummaryField.Rate:
          Cell(context, row.Rate, Number(row.Rate), "num rate");
          break;
        case SummaryField.Total:
          Cell(context, row.Total, Number(row.Total), "num amount", peakTotal > 0 ? 100d * row.Total / peakTotal : null);
          break;
        case SummaryField.Overhealing:
          Cell(context, row.Overhealing, Number(row.Overhealing));
          break;
        case SummaryField.OverhealingRate:
          PercentCell(context, row.OverhealingRate);
          break;
        case SummaryField.PotentialHealing:
          Cell(context, row.PotentialHealing, Number(row.PotentialHealing));
          break;
        case SummaryField.Seconds:
          var seconds = (long)Math.Round(row.Seconds);
          Cell(context, seconds, Number(seconds));
          break;
        case SummaryField.Class:
          writer.Write("<td class=\"class\">");
          context.Text(row.ClassName ?? string.Empty);
          writer.Write("</td>");
          break;
        case SummaryField.Share:
          PercentCell(context, row.PercentOfRaid);
          break;
        case SummaryField.RaidRate:
          Cell(context, row.RaidRate, Number(row.RaidRate));
          break;
        case SummaryField.Group:
          Cell(context, row.Group, row.Group > 0 ? Number(row.Group) : string.Empty);
          break;
        case SummaryField.Healed:
          var healed = row.ReceivedHealing ?? 0;
          NumericCellStart(context, healed);
          context.Text(Number(healed));
          context.GroupAction(row.PlayerKey, "-received", "Healers");
          writer.Write("</td>");
          break;
        case SummaryField.Hits:
          Cell(context, row.Hits, Number(row.Hits));
          break;
        case SummaryField.Average:
          Cell(context, row.Average, Number(row.Average));
          break;
        case SummaryField.Max:
          Cell(context, row.Max, Number(row.Max));
          break;
        case SummaryField.BestSec:
          Cell(context, row.BestSec, Number(row.BestSec));
          break;
        case SummaryField.CritRate:
          PercentCell(context, row.CritRate);
          break;
        case SummaryField.Specials:
          writer.Write("<td class=\"specials\">");
          context.WriteSpecials(row);
          writer.Write("</td>");
          break;
        default:
          throw new ArgumentOutOfRangeException(nameof(columns));
      }
    }
  }

  private static string ContributorId(int rank, int index, bool groupView) =>
    $"{(groupView ? "member" : "contributor")}-{rank.ToString(CultureInfo.InvariantCulture)}-{index.ToString(CultureInfo.InvariantCulture)}";

  private static string ContributorBreakdownId(string bandId, int index) =>
    bandId + "-part-" + index.ToString(CultureInfo.InvariantCulture);

  private static void SummaryName(RaidReportRow row, string? bandId, string? partTarget, RenderContext context, bool groupView)
  {
    var hasContributors = row.Contributors.Count > 0;
    if (!hasContributors && bandId is null && partTarget is null)
    {
      NameText(row, context);
      return;
    }

    context.Write("<div class=\"name-actions\">");
    if (hasContributors)
    {
      context.Write("<button type=\"button\" class=\"contributors-toggle\" disabled=\"disabled\" "
        + "aria-expanded=\"false\" aria-controls=\"");
      context.Attribute(string.Join(' ', row.Contributors.Select((_, index) => ContributorId(row.Rank, index, groupView))));
      context.Write("\" aria-label=\"");
      context.Attribute(row.Name + (groupView ? " members" : " — player and pet rows"));
      context.Write("\"><span class=\"expander-icon\" aria-hidden=\"true\"></span>");
      NameText(row, context);
      context.Write("</button>");
    }
    else
    {
      context.Write("<span>");
      NameText(row, context);
      context.Write("</span>");
    }

    if (bandId is not null) SummaryDetails(row.Name, bandId, context);
    else if (partTarget is not null)
    {
      context.Write("<a class=\"group-action\" href=\"#");
      context.Attribute(partTarget);
      context.Write("\" aria-label=\"");
      context.Attribute("Details for " + row.Name);
      context.Write("\">Details</a>");
    }
    context.Write("</div>");
  }

  private static void SummaryDetails(string name, string bandId, RenderContext context)
  {
    context.Write("<button type=\"button\" class=\"expander summary-details\" hidden=\"hidden\" aria-expanded=\"false\" aria-controls=\"");
    context.Attribute(bandId);
    context.Write("\" aria-label=\"");
    context.Attribute("Details for " + name);
    context.Write("\">Details</button>");
  }

  /*
   * One drill-in table inside a row's band. `Icon` is a mark from the closed set below, chosen by what the table counts, and
   * `AnchorSuffix` is how a link anywhere in the file reaches exactly this table.
   */
  private readonly record struct BreakdownGroup(string Heading, string AnchorSuffix, string Unit, string Icon,
    IReadOnlyList<RaidBreakdownRow> Rows);

  /*
   * Which breakdowns each lane owns for a participant. Every group has exactly one owner, so a person's numbers appear once in
   * the file: what they dealt lives under their Damage row, their healing under the Healing row, and everything that happened TO
   * them (damage taken, who healed them, with which spells) under the Tanking row, beside its Healed column. The Players pane
   * owns whatever no board row of theirs could host.
   */
  private static BreakdownGroup[] LaneGroups(RaidReportLane lane, RaidPlayerReport page) => lane switch
  {
    RaidReportLane.Damage => [new("Damage dealt", "-damage", "Damage", DamageIcon, page.DamageDealt)],
    RaidReportLane.Healing =>
    [
      new("Healing done by spell", "-healing", "Heal", HealingIcon, page.HealingDoneBreakdown),
      new("Healing done by target", "-targets", "Heal", HealingIcon, page.HealingDoneByTarget)
    ],
    RaidReportLane.Tanking =>
    [
      new("Damage taken", "-tanking", "Damaged", TakenIcon, page.DamageTakenBreakdown),
      new("Healing received by healer", "-received", "Heal", HealingIcon, page.Healers),
      new("Healing received by spell", "-received-spells", "Heal", HealingIcon, page.ReceivedSpells)
    ],
    _ => throw new ArgumentOutOfRangeException(nameof(lane), lane, null)
  };

  /// <summary>Which board hosts a breakdown, so a cross-pane action can say where it is going. An unmapped suffix is a bug, not a Tanking row.</summary>
  private static RaidReportLane LaneOwning(string anchorSuffix) => anchorSuffix switch
  {
    "-damage" => RaidReportLane.Damage,
    "-healing" or "-targets" => RaidReportLane.Healing,
    "-tanking" or "-received" or "-received-spells" => RaidReportLane.Tanking,
    _ => throw new ArgumentOutOfRangeException(nameof(anchorSuffix), anchorSuffix, null)
  };

  private static string BandId(string playerKey, RaidReportLane lane) => playerKey + "-" + lane.ToString().ToLowerInvariant() + "-band";

  /*
   * The band is a table row after its owner and any contributor rows. Sorting moves all of them together.
   * It is NOT `hidden` in the markup — an unopened band is hidden by class, so with JavaScript off every breakdown is still in the
   * page as a native disclosure. The `hidden` attribute is reserved for rows a filter removed, which even printing leaves removed:
   * filtered out is the operator's own answer, not something the printer should quietly undo.
   */
  private static void DetailBand(string playerKey, string bandId, int colspan,
    IReadOnlyList<BreakdownGroup> groups, RenderContext context, bool hasContributors = false)
  {
    var writer = context.Writer;
    writer.Write("<tr class=\"detail\" id=\"");
    context.Attribute(bandId);
    writer.Write("\"><td colspan=\"");
    writer.Write(Number(colspan));
    writer.Write("\">\n<details>\n<summary>");
    context.Text(string.Join(" · ", groups.Select(group => group.Heading)));
    writer.Write("</summary>\n");

    foreach (var group in groups) BreakdownSection(playerKey, group, context, hasContributors ? bandId : null);

    writer.Write("</details>\n</td></tr>\n");
  }

  private static void BreakdownSection(string playerKey, BreakdownGroup group, RenderContext context, string? contributorBand)
  {
    var writer = context.Writer;
    writer.Write("<h4>");
    writer.Write(Icon(group.Icon));
    context.Text(group.Heading);
    writer.Write(" (");
    writer.Write(Number(group.Rows.Count));
    writer.Write(")</h4>\n<div id=\"");
    context.Attribute(playerKey + group.AnchorSuffix);
    writer.Write("\">\n");
    BreakdownTable(group.Rows, group.Unit, context, contributorBand);
    writer.Write("</div>\n");
  }

  // ---------------------------------------------------------------- charts

  // Keep the raid line on its own scale so it doesn't flatten player lines.
  private static void Charts(RaidSummarySection section, BoardViews views, RenderContext context)
  {
    var id = views.ChartsId;
    OpenBoardPane(id, views.Id, views.Title + " Charts", context);
    context.Write("<div class=\"board-toolbar\">");
    BoardViewSwitch(views, id, context);
    context.Write("</div>\n");
    if (section.Chart is { } top) Chart(top, context);
    if (section.RaidChart is { } raid) Chart(raid, context);
    context.Write("</section>\n");
  }

  // The inline SVG lifts its pen across silence; the legend toggles its own figure's paths.
  private static void Chart(RaidReportChart chart, RenderContext context)
  {
    var writer = context.Writer;
    var series = chart.Series.Where(entry => entry.Points.Count > 0).ToList();
    if (series.Count == 0) return;

    var from = chart.FromTime;
    var to = chart.ToTime;
    if (!(to > from)) to = from + 1;

    var plotted = new (IReadOnlyList<RaidReportPoint> Points, long Peak)[series.Count];
    var axisPeak = 1L;
    for (var i = 0; i < series.Count; i++)
    {
      context.Stop.ThrowIfCancellationRequested();
      var points = Reduce(series[i].Points, from, to);
      var peak = 1L;
      foreach (var point in points)
        if (point.Time >= from && point.Time <= to) peak = Math.Max(peak, point.PerSecond);
      plotted[i] = (points, peak);
      if (chart.Aggregate || StartsVisible(i)) axisPeak = Math.Max(axisPeak, peak);
    }

    writer.Write("<figure class=\"chart\">\n<figcaption><strong>");
    context.Text(chart.Title);
    writer.Write("</strong> · ");
    writer.Write(Number(chart.WindowSeconds));
    writer.Write("-second rolling rate");
    var note = ResolutionNote(series);
    if (note is not null)
    {
      writer.Write(" · ");
      context.Text(note);
    }
    writer.Write("</figcaption>\n");
    writer.Write("<svg viewBox=\"0 0 ");
    writer.Write(Invariant(ChartWidth));
    writer.Write(' ');
    writer.Write(Invariant(ChartHeight));
    writer.Write("\" role=\"img\" preserveAspectRatio=\"xMidYMid meet\" xmlns=\"http://www.w3.org/2000/svg\">\n");

    var plotWidth = ChartWidth - PlotLeft - PlotRight;
    var plotHeight = ChartHeight - PlotTop - PlotBottom;

    writer.Write("<g class=\"rate-axis\">\n");
    for (var line = 0; line <= RateIntervals; line++)
    {
      var y = PlotTop + plotHeight - plotHeight * line / RateIntervals;
      writer.Write("<line class=\"grid\" x1=\"");
      writer.Write(Invariant(PlotLeft));
      writer.Write("\" y1=\"");
      writer.Write(Invariant(y));
      writer.Write("\" x2=\"");
      writer.Write(Invariant(PlotLeft + plotWidth));
      writer.Write("\" y2=\"");
      writer.Write(Invariant(y));
      writer.Write("\"/>\n");

      writer.Write("<text class=\"axis\" x=\"");
      writer.Write(Invariant(PlotLeft - 6));
      writer.Write("\" y=\"");
      writer.Write(Invariant(y + 4));
      writer.Write("\" text-anchor=\"end\">");
      context.Text(ChartTick(axisPeak, line));
      writer.Write("</text>\n");
    }
    writer.Write("</g>\n");

    // Full clock stamps need room for the inward-facing endpoints as well as the centred labels.
    const int intervals = 3;
    for (var tick = 0; tick <= intervals; tick++)
    {
      var time = from + (to - from) * tick / intervals;
      var x = Invariant(PlotLeft + plotWidth * tick / intervals);
      writer.Write("<line class=\"grid\" x1=\"");
      writer.Write(x);
      writer.Write("\" y1=\"");
      writer.Write(Invariant(PlotTop + plotHeight));
      writer.Write("\" x2=\"");
      writer.Write(x);
      writer.Write("\" y2=\"");
      writer.Write(Invariant(PlotTop + plotHeight + 4));
      writer.Write("\"/>\n");

      writer.Write("<text class=\"axis\" x=\"");
      writer.Write(x);
      writer.Write("\" y=\"");
      writer.Write(Invariant(PlotTop + plotHeight + 18));
      writer.Write("\" text-anchor=\"");
      writer.Write(tick == 0 ? "start" : tick == intervals ? "end" : "middle");
      writer.Write("\">");
      context.Text(Stamp(time));
      writer.Write("</text>\n");
    }

    // Store each path at its own scale, relative to the baseline. Changing the visible peak then only scales Y.
    writer.Write("<g transform=\"translate(0 ");
    writer.Write(Invariant(PlotTop + plotHeight));
    writer.Write(")\">\n");
    for (var index = 0; index < series.Count; index++)
    {
      var entry = series[index];
      var (points, peak) = plotted[index];
      context.Stop.ThrowIfCancellationRequested();
      var visible = chart.Aggregate || StartsVisible(index);

      writer.Write(chart.Aggregate ? "<path class=\"series aggregate\" data-series=\"" : "<path class=\"series\" data-series=\"");
      context.Attribute(index.ToString(CultureInfo.InvariantCulture));
      writer.Write("\" fill=\"none\" stroke=\"");
      writer.Write(ChartColour(chart.Aggregate, index));
      writer.Write('"');
      if (!chart.Aggregate) ChartScaleData(peak, context);
      if (!visible) writer.Write(" visibility=\"hidden\"");
      else if (peak != axisPeak)
      {
        writer.Write(" transform=\"scale(1 ");
        writer.Write((peak / (double)axisPeak).ToString("R", CultureInfo.InvariantCulture));
        writer.Write(")\"");
      }
      writer.Write(" stroke-linecap=\"round\" d=\"");
      context.Attribute(Line(points, from, to, peak, plotWidth, plotHeight, ReferenceEquals(points, entry.Points)));
      writer.Write("\">\n<title>");
      context.Text(entry.Name + ": " + Number(entry.TotalAmount) + " total in this window");
      writer.Write("</title>\n</path>\n");
    }
    writer.Write("</g>\n");

    if (!chart.Aggregate)
    {
      writer.Write("<text class=\"chart-empty\" x=\"");
      writer.Write(Invariant(PlotLeft + plotWidth / 2));
      writer.Write("\" y=\"");
      writer.Write(Invariant(PlotTop + plotHeight / 2));
      writer.Write("\" text-anchor=\"middle\" visibility=\"hidden\">Select a line to plot</text>\n");
    }
    writer.Write("</svg>\n");
    ChartLegend(series, chart.Aggregate, context);
    writer.Write("</figure>\n");
  }

  private static string ChartTick(long peak, int tick) => StatsUtil.FormatTotals((long)((Int128)peak * tick / RateIntervals));

  private static void ChartScaleData(long peak, RenderContext context)
  {
    var writer = context.Writer;
    writer.Write(" data-peak=\"");
    writer.Write(peak.ToString(CultureInfo.InvariantCulture));
    writer.Write('"');
    // Every possible maximum is one of these peaks; keep the report's own formatting when the active peak changes.
    for (var tick = 0; tick <= RateIntervals; tick++)
    {
      writer.Write(" data-tick-");
      writer.Write(tick.ToString(CultureInfo.InvariantCulture));
      writer.Write("=\"");
      context.Attribute(ChartTick(peak, tick));
      writer.Write('"');
    }
  }

  private static void ChartLegend(List<RaidReportSeries> series, bool aggregate, RenderContext context)
  {
    var writer = context.Writer;
    writer.Write(aggregate ? "<ul class=\"legend\">\n" : "<ul class=\"legend\" aria-label=\"Lines to plot\">\n");
    for (var index = 0; index < series.Count; index++)
    {
      var entry = series[index];
      writer.Write(aggregate ? "<li><div class=\"swatch aggregate\" title=\"" : "<li><label class=\"swatch\" title=\"");
      context.Attribute(entry.Name + ": " + Number(entry.TotalAmount) + " total in this window");
      writer.Write("\">");
      if (!aggregate)
      {
        writer.Write("<input type=\"checkbox\" class=\"series-toggle\" autocomplete=\"off\" disabled=\"disabled\" data-series=\"");
        context.Attribute(index.ToString(CultureInfo.InvariantCulture));
        writer.Write("\" aria-label=\"");
        context.Attribute("Plot " + entry.Name);
        writer.Write(StartsVisible(index) ? "\" checked=\"checked\">" : "\">");
      }
      writer.Write("<span class=\"swatch-colour\" aria-hidden=\"true\" style=\"background:");
      writer.Write(ChartColour(aggregate, index));
      writer.Write("\"></span><span class=\"swatch-name\">");
      NameText(entry, context);
      writer.Write("</span><span class=\"swatch-total\">");
      context.Text(StatsUtil.FormatTotals(entry.TotalAmount));
      writer.Write(aggregate ? "</span></div></li>\n" : "</span></label></li>\n");
    }

    writer.Write("</ul>\n");
  }

  private static bool StartsVisible(int index) => index < InitiallyVisibleSeries;

  private static string ChartColour(bool aggregate, int index) => aggregate ? "var(--chart-raid)"
    : $"var(--chart-{(index + 1).ToString(CultureInfo.InvariantCulture)})";

  /// <summary>One `d` attribute: a subpath per continuous run, broken where this lane has no samples for a while.</summary>
  private static string Line(IReadOnlyList<RaidReportPoint> points, double from, double to, long peak,
    double plotWidth, double plotHeight, bool detectSilence)
  {
    var builder = new StringBuilder(points.Count * 16);
    var previousTime = double.NaN;
    var runLength = 0;

    foreach (var point in points)
    {
      if (point.Time < from || point.Time > to) continue;

      if (point.StartsRun || (detectSilence && point.Time - previousTime > FightProjection.EngagementGapS))
      {
        EndRun();
        runLength = 0;
      }
      previousTime = point.Time;

      var x = PlotLeft + plotWidth * ((point.Time - from) / (to - from));
      var y = -plotHeight * Math.Clamp(point.PerSecond / (double)peak, 0d, 1d);

      builder.Append(runLength++ == 0 ? 'M' : 'L');
      builder.Append(Invariant(x));
      builder.Append(' ');
      builder.Append(Invariant(y));
    }

    EndRun();
    return builder.ToString();

    // A move alone draws nothing; a zero-length segment with round caps draws a lone sample as a dot.
    void EndRun()
    {
      if (runLength == 1) builder.Append("h0");
    }
  }

  // Label raw runs before keeping the bucket extremes and edges, so discarded points cannot bridge a gap.
  private static IReadOnlyList<RaidReportPoint> Reduce(IReadOnlyList<RaidReportPoint> points, double from, double to)
  {
    if (points.Count <= MaxPointsPerSeries) return points;

    var width = Math.Max(1d, Math.Ceiling((to - from) / ChartBucketCount));
    var kept = new List<RaidReportPoint>(MaxPointsPerSeries);
    var run = 0;
    var lastKeptRun = -1;
    var lastKeptIndex = -1;
    for (var index = 0; index < points.Count;)
    {
      var bucket = BucketOf(points[index].Time);
      if (BeginsRun(index)) run++;
      var first = (Index: index, Run: run);
      var low = first;
      var high = first;
      var last = first;
      for (index++; index < points.Count && BucketOf(points[index].Time) == bucket; index++)
      {
        if (BeginsRun(index)) run++;
        last = (index, run);
        if (points[index].PerSecond < points[low.Index].PerSecond) low = last;
        if (points[index].PerSecond > points[high.Index].PerSecond) high = last;
      }

      Keep(first);
      Keep(low.Index <= high.Index ? low : high);
      Keep(low.Index <= high.Index ? high : low);
      Keep(last);
    }

    return kept;

    // The endpoint belongs to the last bucket, not an extra bucket of its own.
    int BucketOf(double time) => (int)Math.Clamp(Math.Floor((time - from) / width), 0, ChartBucketCount - 1);

    bool BeginsRun(int index) => index > 0 && (points[index].StartsRun
      || points[index].Time - points[index - 1].Time > FightProjection.EngagementGapS);

    void Keep((int Index, int Run) sample)
    {
      if (sample.Index == lastKeptIndex) return;
      var point = points[sample.Index];
      kept.Add(new RaidReportPoint(point.Time, point.WindowTotal, point.PerSecond, sample.Run != lastKeptRun));
      lastKeptRun = sample.Run;
      lastKeptIndex = sample.Index;
    }
  }

  private static string? ResolutionNote(IReadOnlyList<RaidReportSeries> series)
  {
    var longest = series.Max(entry => entry.Points.Count);
    if (longest <= MaxPointsPerSeries) return null;
    return "Long session: charts keep bucket extremes and may omit short runs. Separate runs are never joined.";
  }

  // ---------------------------------------------------------------- spell counts

  private static void Spells(RaidReportData data, RenderContext context)
  {
    var groups = data.SpellClasses;
    var writer = context.Writer;
    writer.Write("<section class=\"pane\" id=\"");
    writer.Write(SpellPaneId);
    writer.Write("\">\n<h2>Spell Counts by Class</h2>\n");
    writer.Write("<details class=\"help-block\"><summary>About spell counts</summary><p>Beneficial spells may qualify in the "
      + "lead-in or tail of an included fight. Blank cells mean no eligible event was observed. Casts and spells received are counted "
      + "separately; class is determined at the event's time. In Casts, interruptions are shown in parentheses beside the completed "
      + "cast count.</p></details>\n");

    if (groups.Count == 0)
    {
      writer.Write("<p class=\"empty\">No casts or spells received were recorded for the selected fights.</p>\n</section>\n");
      return;
    }

    // Each class appears once; its native disclosure works without JavaScript.
    foreach (var group in groups)
    {
      context.Stop.ThrowIfCancellationRequested();
      writer.Write("<details class=\"band\" id=\"");
      context.Attribute(ClassAnchor(group));
      writer.Write("\">\n<summary>");
      context.Text(group.ClassName);
      writer.Write(" — ");
      writer.Write(Number(group.CastTotal));
      writer.Write(" casts");
      if (group.InterruptedTotal > 0)
      {
        writer.Write(" / ");
        writer.Write(Number(group.InterruptedTotal));
        writer.Write(" interrupted");
      }
      writer.Write(" · ");
      writer.Write(Number(group.ReceivedTotal));
      writer.Write(" received</summary>\n");

      if (group.Players.Count > 0)
      {
        writer.Write("<h3 id=\"spell-head-");
        context.Attribute(RaidReportId.SectionKey(group.ClassName));
        writer.Write("\">");
        context.Text(group.ClassName);
        writer.Write("</h3>\n");
      }

      SpellMatrix(group, group.Casts, context, received: false);
      SpellMatrix(group, group.Received, context, received: true);
      writer.Write("</details>\n");
    }

    writer.Write("</section>\n");
  }

  private static void SpellMatrix(RaidSpellClassGroup group, IReadOnlyList<RaidSpellRow> rows,
    RenderContext context, bool received)
  {
    var writer = context.Writer;
    if (rows.Count == 0)
    {
      writer.Write(received ? "<p class=\"empty\">No spells received in this group.</p>\n"
        : "<p class=\"empty\">No casts in this group.</p>\n");
      return;
    }

    writer.Write("<div class=\"matrix\">\n<h4>");
    context.Text(received ? "Received" : "Casts");
    writer.Write(" (");
    writer.Write(Number(rows.Count));
    writer.Write(")</h4>\n");
    if (group.Players.Count >= 10 || rows.Count >= 30)
    {
      writer.Write("<div class=\"matrix-search\" hidden><label>Find spells <input type=\"search\" class=\"spell-search\"></label> "
        + "<label>Find players <input type=\"search\" class=\"actor-search\"></label></div>\n");
    }

    writer.Write("<div class=\"scroll\">\n<table class=\"matrix sortable\">\n");
    writer.Write("<thead><tr><th scope=\"col\">Spell</th><th scope=\"col\" class=\"num sort\">Total</th>");
    foreach (var column in group.Players)
    {
      writer.Write("<th scope=\"col\" class=\"num actor sort\"><span class=\"actor-name\">");
      context.Text(column.Name);
      writer.Write("</span></th>");
    }

    writer.Write("</tr></thead>\n<tbody>\n");

    foreach (var row in rows)
    {
      context.Stop.ThrowIfCancellationRequested();
      writer.Write("<tr class=\"row\"><th scope=\"row\">");
      context.Text(row.Spell);
      writer.Write("</th>");
      Cell(context, row.Total, Number(row.Total));

      foreach (var column in group.Players)
      {
        /*
         * A missing cell is blank, not zero: in a class matrix of forty spells by twenty players almost every cell is empty,
         * and printing `0` in them would make a sparse answer look like a measured one. The sort key still says 0 so an
         * operator can order a column without blanks scattering through it.
         */
        var has = row.ByPlayer.TryGetValue(column.Name, out var count);
        var interrupts = received ? 0u : row.InterruptedByPlayer.GetValueOrDefault(column.Name);
        if (!has && interrupts == 0)
        {
          writer.Write("<td class=\"num blank\" data-sort=\"0\"></td>");
        }
        else
        {
          Cell(context, count, interrupts == 0 ? Number(count) : $"{Number(count)} ({Number(interrupts)})");
        }
      }

      writer.Write("</tr>\n");
    }

    writer.Write("</tbody>\n</table>\n</div>\n</div>\n");
  }

  // ---------------------------------------------------------------- fight lives

  /*
   * The selection itself, as a table rather than a paragraph: an operator exporting twenty thousand fight lives is not served by a
   * summary line at the top and nothing else. HP alone needs a sort key: clock text is ISO, search reads the name cell, and
   * Length isn't sortable. Avoid duplicating cell values in a table that can run to tens of thousands of rows.
   */
  private static void Fights(RaidReportData data, RenderContext context)
  {
    var writer = context.Writer;
    writer.Write("<section class=\"pane\" id=\"");
    writer.Write(FightPaneId);
    writer.Write("\">\n<h2>Fight List</h2>\n");
    writer.Write("<dl class=\"facts\">\n");
    Fact(context, "Selected", EncounterWords(data.Fights));
    Fact(context, "Envelope", ClockRange(data));
    Fact(context, "Combat duration", Duration(data.CombatSeconds));
    writer.Write("</dl>\n");

    if (data.Fights.Count == 0)
    {
      writer.Write("<p class=\"empty\">No fight lives inside this export.</p>\n</section>\n");
      return;
    }

    Tools(context, "Find fight", data.Fights.Count, []);
    writer.Write("<div class=\"scroll\">\n<table class=\"board sortable\">\n<thead><tr>");
    Header(context, "Name", "name sort");
    Header(context, "HP", "num sort");
    Header(context, "Initial Hit Time", "sort");
    Header(context, "Last Action Time", "sort");
    Header(context, "Length");
    writer.Write("</tr></thead>\n<tbody>\n");

    foreach (var fight in data.Fights)
    {
      context.Stop.ThrowIfCancellationRequested();
      writer.Write("<tr class=\"row\"><td>");
      context.Text(fight.Name);
      writer.Write("</td>");
      Cell(context, fight.Hp, StatsUtil.FormatTotals(fight.Hp, 0));
      writer.Write("<td>");
      context.Text(Stamp(fight.BeginTime));
      writer.Write("</td><td>");
      context.Text(Stamp(fight.LastTime));
      writer.Write("</td><td>");
      context.Text(Duration(Math.Max(1, Math.Round(fight.LastTime - fight.BeginTime + 1))));
      writer.Write("</tr>\n");
    }

    writer.Write("</tbody>\n</table>\n</div>\n</section>\n");
  }

  // ---------------------------------------------------------------- participants

  /*
   * The Players columns, in the order the pane writes them - the same discipline a board's column list is: the drill-in's colspan
   * comes from this list too, so growing the pane cannot silently mis-span its band.
   */
  private static readonly (string Word, string Classes)[] PlayerColumns =
  [
    ("Name", "name sort"),
    ("Class", "class sort"),
    ("Damage Dealt", "num sort"),
    ("Damage Taken", "num sort"),
    ("Healing Done", "num sort"),
    ("Healing Received", "num sort")
  ];

  /*
   * Everyone the report knows about, including names no board row would have shown - a player whose only numbers are healing
   * received, a pet nobody claimed. Each row expands into whatever this pane owns for that name, which is exactly the groups no
   * Damage/Healing/Tanking row of theirs could host; a participant with a full set of board rows has nothing left over here.
   */
  private static void People(RaidReportData data, RenderContext context)
  {
    var writer = context.Writer;
    writer.Write("<section class=\"pane\" id=\"");
    writer.Write(PlayerPaneId);
    writer.Write("\">\n<h2>Players</h2>\n");

    if (data.Players.Count == 0)
    {
      writer.Write("<p class=\"empty\">No participant had numbers inside this selection.</p>\n</section>\n");
      return;
    }

    Tools(context, "Find player", data.Players.Count, ClassOptions(data.Players.Select(player => player.ClassName)));

    writer.Write("<div class=\"scroll\">\n<table class=\"board sortable\">\n<thead><tr>");
    foreach (var (word, classes) in PlayerColumns) Header(context, word, classes);
    writer.Write("</tr></thead>\n<tbody>\n");

    foreach (var player in data.Players)
    {
      context.Stop.ThrowIfCancellationRequested();
      var leftovers = LeftoverGroups(player, context);
      var bandId = leftovers.Count > 0 ? player.Key + "-left-band" : null;
      OpenRow(player.Name, player.ClassName, bandId, context);
      writer.Write("<td class=\"name\">");
      PlayerName(bandId, player.Name, "additional", context);
      writer.Write("</td><td class=\"class\">");
      context.Text(ClassWords(player));
      writer.Write("</td>");
      PeopleCell(player.DamageDone, player, "-damage", context);
      PeopleCell(player.DamageTaken, player, "-tanking", context);
      PeopleCell(player.HealingDone, player, "-healing", context);
      PeopleCell(player.HealingReceived, player, "-received", context);
      writer.Write("</tr>\n");

      if (bandId is not null) DetailBand(player.Key, bandId, PlayerColumns.Length, leftovers, context);
    }

    writer.Write("</tbody>\n</table>\n</div>\n</section>\n");
  }

  private static void PeopleCell(long value, RaidPlayerReport player, string anchorSuffix, RenderContext context)
  {
    var writer = context.Writer;
    writer.Write("<td class=\"num\" data-sort=\"");
    context.Attribute(value.ToString(CultureInfo.InvariantCulture));
    writer.Write("\">");

    context.Text(Number(value));

    /*
     * The number is data and the word beside it is the action: this column's own breakdown, not "wherever this name lives". A zero
     * gets no button - there is nothing under it to open, and a control on an empty answer teaches readers to distrust controls.
     */
    if (value > 0) context.GroupAction(player.Key, anchorSuffix, "Breakdown");
    writer.Write("</td>");
  }

  /// <summary>The breakdowns no board row of this participant's could host, because they had no row in that lane.</summary>
  private static List<BreakdownGroup> LeftoverGroups(RaidPlayerReport player, RenderContext context)
  {
    var leftovers = new List<BreakdownGroup>();
    foreach (var lane in new[] { RaidReportLane.Damage, RaidReportLane.Healing, RaidReportLane.Tanking })
    {
      if (context.HasBoardRow(player.Key, lane)) continue;
      leftovers.AddRange(LaneGroups(lane, player).Where(group => group.Rows.Count > 0));
    }

    return leftovers;
  }

  // ---------------------------------------------------------------- deaths

  private static string DeathId(int index) => "death-" + (index + 1).ToString(CultureInfo.InvariantCulture);

  private static void DeathLog(IReadOnlyList<RaidReportDeath> deaths, RenderContext context)
  {
    var writer = context.Writer;
    writer.Write("<section class=\"pane death-log\" id=\"");
    context.Attribute(DeathPaneId);
    writer.Write("\"><h2>Death Log</h2>\n");
    Tools(context, "Find player", deaths.Count, []);
    writer.Write("<div class=\"scroll\"><table class=\"board sortable\" aria-label=\"Death Log\"><thead><tr>");
    Header(context, "Time", "sort");
    Header(context, "Name", "name sort");
    Header(context, "Killed by", "sort");
    writer.Write("</tr></thead><tbody>\n");
    for (var i = 0; i < deaths.Count; i++)
    {
      context.Stop.ThrowIfCancellationRequested();
      var death = deaths[i];
      var id = DeathId(i);
      OpenRow(death.Name, null, id, context);
      writer.Write("<td class=\"death-time\">");
      context.Text(Stamp(death.Time));
      writer.Write("</td><td class=\"name\">");
      PlayerName(id, death.Name, "death at " + Stamp(death.Time), context);
      writer.Write("</td><td>");
      context.Text(string.IsNullOrEmpty(death.Killer) ? "—" : death.Killer);
      writer.Write("</td></tr>\n");
      DeathBand(id, death, context);
    }
    writer.Write("</tbody></table></div></section>\n");
  }

  private static void DeathBand(string id, RaidReportDeath death, RenderContext context)
  {
    context.Write("<tr class=\"detail\" id=\"");
    context.Attribute(id);
    context.Write("\"><td colspan=\"3\"><details><summary>Death details</summary>\n");
    if (death.Activity.Count > 0)
    {
      context.Write("<p class=\"muted\">");
      context.Write(Number(RaidReportAnnotations.DeathLookback));
      context.Write("-second lookback. Damage is from selected fights. "
        + "Events in the death second may have happened before or after the death.</p>\n");
    }

    context.Write("<table class=\"compact death-activity\"><thead><tr><th scope=\"col\">Time</th>"
      + "<th scope=\"col\">Received Damage</th><th scope=\"col\">Received Healing</th>"
      + "<th scope=\"col\">Received Spells</th></tr></thead><tbody>\n");
    var activity = death.Activity;
    for (var first = 0; first < activity.Count;)
    {
      var time = activity[first].Time;
      var end = first + 1;
      while (end < activity.Count && activity[end].Time == time) end++;

      context.Write("<tr>");
      DeathTimeCell(time, context);
      DeathActivityCell(activity, first, end, RaidDeathEventType.Damage, context);
      DeathActivityCell(activity, first, end, RaidDeathEventType.Healing, context);
      DeathActivityCell(activity, first, end, RaidDeathEventType.Spell, context);
      context.Write("</tr>\n");
      first = end;
    }

    context.Write("<tr class=\"death-result\">");
    DeathTimeCell(death.Time, context);
    context.Write("<td colspan=\"3\" class=\"death-message\">");
    context.Text(string.IsNullOrEmpty(death.Message) ? death.Name + " died." : death.Message);
    context.Write("</td></tr>\n</tbody></table>\n</details></td></tr>\n");
  }

  private static void DeathTimeCell(double time, RenderContext context)
  {
    context.Write("<td class=\"death-time\">");
    context.Text(DateUtil.FromDotNetSeconds(time).ToString("HH:mm:ss", CultureInfo.InvariantCulture));
    context.Write("</td>");
  }

  private static void DeathActivityCell(IReadOnlyList<RaidDeathActivity> activity, int start, int end,
    RaidDeathEventType type, RenderContext context)
  {
    context.Write("<td>");
    for (var i = start; i < end; i++)
    {
      var entry = activity[i];
      if (entry.Type != type) continue;
      context.Stop.ThrowIfCancellationRequested();
      context.Write("<div class=\"death-entry\">");
      if (!string.IsNullOrEmpty(entry.Source))
      {
        context.Write("<strong>");
        context.Text(entry.Source);
        context.Write("</strong> ");
      }
      if (entry.Amount is { } amount) context.Write(Number(amount));
      if (!string.IsNullOrEmpty(entry.Detail))
      {
        if (entry.Amount is not null) context.Write(" <span class=\"muted\">(");
        context.Text(entry.Detail);
        if (entry.Amount is not null) context.Write(")</span>");
      }
      context.Write("</div>");
    }
    context.Write("</td>");
  }

  // ---------------------------------------------------------------- shared table furniture

  private static void OpenRow(string name, string? className, string? bandId, RenderContext context)
  {
    var writer = context.Writer;
    writer.Write("<tr class=\"row\" data-name=\"");
    context.Attribute(name.ToLowerInvariant());
    writer.Write("\" data-class=\"");
    context.Attribute((className ?? string.Empty).ToLowerInvariant());
    writer.Write('"');
    if (bandId is not null)
    {
      writer.Write(" data-band=\"");
      context.Attribute(bandId);
      writer.Write('"');
    }
    writer.Write('>');
  }

  private static void PlayerName(string? bandId, string name, string section, RenderContext context)
  {
    if (bandId is not null)
    {
      context.Write("<button type=\"button\" class=\"expander\" disabled=\"disabled\" aria-expanded=\"false\" aria-controls=\"");
      context.Attribute(bandId);
      context.Write("\" aria-label=\"");
      context.Attribute($"{name} — {section.ToLowerInvariant()} details");
      context.Write("\"><span aria-hidden=\"true\" class=\"expander-icon\"></span>");
    }

    NameText(name, context);
    if (bandId is not null) context.Write("</button>");
  }

  private static void NameText(RaidReportRow row, RenderContext context) =>
    NameText(row.Name, row.ShowsPets ? row.PagePerson : null, context);

  private static void NameText(RaidReportSeries series, RenderContext context) =>
    NameText(series.Name, series.ShowsPets ? series.PagePerson : null, context);

  private static void NameText(string name, RenderContext context) => NameText(name, null, context);

  // A combined row's person is supplied as identity; ordinary names (including an actual pet name) are exact.
  private static void NameText(string name, string? combinedPersonName, RenderContext context)
  {
    if (combinedPersonName is not null)
    {
      context.Text(combinedPersonName);
      context.Write(" <span class=\"pet-tag\">+Pets</span>");
    }
    else context.Text(name);
  }

  // The desktop's marks, drawn offline in currentColor and always paired with visible text.
  private const string DamageIcon = "i-damage";
  private const string HealingIcon = "i-healing";
  private const string TakenIcon = "i-taken";
  private const string SpellCountsIcon = "i-calculator";

  private const string IconDefs = "<svg class=\"icon-defs\" aria-hidden=\"true\" focusable=\"false\" xmlns=\"http://www.w3.org/2000/svg\">"
    + "<symbol id=\"i-damage\" viewBox=\"0 0 12 12\"><path d=\"M6 0l1.4 4.6L12 6l-4.6 1.4L6 12l-1.4-4.6L0 6l4.6-1.4Z\"/></symbol>"
    + "<symbol id=\"i-healing\" viewBox=\"0 0 12 12\"><path d=\"M6 10.9 1.8 6.7A2.55 2.55 0 0 1 5.4 3.1L6 3.7l.6-.6a2.55 2.55 0 0 1 3.6 3.6Z\"/></symbol>"
    + "<symbol id=\"i-taken\" viewBox=\"0 0 12 12\"><path d=\"M6 .7 1.5 2.4v3.4c0 2.6 1.8 4.7 4.5 5.5 2.7-.8 4.5-2.9 4.5-5.5V2.4Z\"/></symbol>"
    + "<symbol id=\"i-calculator\" viewBox=\"0 0 12 12\"><path fill-rule=\"evenodd\" d=\"M3 .5h6a1.5 1.5 0 0 1 1.5 1.5v8A1.5 1.5 0 0 1 9 11.5H3A1.5 1.5 0 0 1 1.5 10V2A1.5 1.5 0 0 1 3 .5ZM3 2h6v2H3Zm0 3.5h2v1.5H3Zm4 0h2v1.5H7ZM3 8h2v2H3Zm4 0h2v2H7Z\"/></symbol>"
    + "</svg>";

  /// <summary>A fixed mark from the set above. Data never reaches here.</summary>
  private static string Icon(string name) => "<svg class=\"icon\" aria-hidden=\"true\"><use href=\"#" + name + "\"/></svg>";

  /*
   * A column's one-line definition rides as a native tooltip on the header cell, marked by a dotted underline. It is deliberately
   * NOT a disclosure: an inline <details> in a <th> costs a second line box (measured 52px against 32px plain), which pushes the
   * sort arrow under the word and makes the header row uneven - and any number of them could be open on top of each other.
   * A tooltip needs no script, no click target inside a sortable cell, and no state to unwind for print.
   */
  private static void Header(RenderContext context, string text, string classes = "", bool descending = false)
  {
    var writer = context.Writer;
    var help = ColumnHelp(text);
    var css = help is null ? classes : classes.Length > 0 ? classes + " has-help" : "has-help";
    writer.Write("<th scope=\"col\"");
    if (css.Length > 0)
    {
      writer.Write(" class=\"");
      writer.Write(css);
      writer.Write('"');
    }

    if (descending) writer.Write(" aria-sort=\"descending\"");
    if (help is not null)
    {
      writer.Write(" title=\"");
      context.Attribute($"{text}: {help}");
      writer.Write('"');
    }

    /* The cell's content stays plain text: a nested element here would make a header word harder to read out of the file. */
    writer.Write('>');
    context.Text(text);
    writer.Write("</th>");
  }

  private const string SpecialsLegend = "6: Staunch Recovery, 7: Intensity, D: Dragon Glyph, G: Destruction Glyph, H: Harm Touch, "
    + "L: Life Burn, M: Mana Burn, S: Arcane Secrets, X: Death.";

  private static string? ColumnHelp(string text) => text switch
  {
    "#" => "opening rank, unchanged by sorting.",
    "DPS" => "damage divided by this row's Sec.",
    "HPS" => "healing divided by this row's Sec.",
    "SDPS" => "damage divided by the raid's time.",
    "SHPS" => "healing divided by the raid's time.",
    "Sec" => "recorded combat duration, including pauses.",
    "% Total" => "this row's share of the board's total.",
    "Over Healed" => "healing in excess of the target's missing health.",
    "Potential Heals" => "effective healing plus overhealing.",
    "% Over" => "the share of Potential Heals that was overhealing.",
    "% Crit" => "the share of hits or heals that were critical.",
    "Best Sec" => "highest damage in one log second; group rows combine damage in the same second.",
    "Group" => "assigned raid group; blank means unassigned.",
    "Specials" => SpecialsLegend,
    "HP" => "damage received by this target during the fight.",
    _ => null
  };

  private static void Fact(RenderContext context, string label, string value)
  {
    var writer = context.Writer;
    writer.Write("<dt>");
    context.Text(label);
    writer.Write("</dt><dd>");
    context.Text(value);
    writer.Write("</dd>\n");
  }

  private static List<string> ClassOptions(IEnumerable<string?> names) =>
    [.. names.OfType<string>().Where(name => name.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
      .Order(StringComparer.OrdinalIgnoreCase)];

  // Without the script these controls can do nothing; the table and native chart disclosure still work.
  private static void Tools(RenderContext context, string prompt, int total, List<string> classes,
    IReadOnlyList<SummaryColumn>? columns = null)
  {
    var writer = context.Writer;
    writer.Write("<div class=\"tools\" hidden><span class=\"count\" data-role=\"filter-count\" aria-live=\"polite\">");
    writer.Write(Count(total, "row", "rows"));
    writer.Write("</span><input type=\"search\" data-filter=\"name\" aria-label=\"");
    context.Attribute(prompt);
    writer.Write("\" placeholder=\"");
    context.Attribute(prompt);
    writer.Write("\">");
    if (classes.Count > 0)
    {
      writer.Write("<select aria-label=\"Filter by class\" data-filter=\"class\"><option value=\"\">All classes</option>");
      foreach (var name in classes)
      {
        writer.Write("<option value=\"");
        context.Attribute(name.ToLowerInvariant());
        writer.Write("\">");
        context.Text(name);
        writer.Write("</option>");
      }
      writer.Write("</select>");
    }
    writer.Write("<button type=\"button\" class=\"clear-filters\" hidden>Clear filters</button>");

    if (columns is not null)
    {
      writer.Write("<span class=\"sort-note\" role=\"status\" hidden></span>");
      ColumnPicker(columns, context);
    }
    writer.Write("</div>\n");
  }

  private static void ColumnPicker(IReadOnlyList<SummaryColumn> columns, RenderContext context)
  {
    var writer = context.Writer;
    writer.Write("<details class=\"columns\"><summary>Columns</summary><div class=\"column-options\">\n");
    for (var i = 0; i < columns.Count; i++)
    {
      if (!columns[i].Optional) continue;
      writer.Write("<label><input type=\"checkbox\" data-column=\"");
      writer.Write(i.ToString(CultureInfo.InvariantCulture));
      writer.Write("\"> ");
      context.Text(columns[i].Word);
      writer.Write("</label>\n");
    }
    writer.Write("</div></details>");
  }

  private static void PercentCell(RenderContext context, float percent)
  {
    if (!float.IsFinite(percent)) Cell(context, 0, string.Empty);
    else Cell(context, (long)Math.Round((double)percent * 100), percent.ToString("0.##", CultureInfo.InvariantCulture) + "%");
  }

  private static void Cell(RenderContext context, long sortValue, string display, string classes = "num", double? bar = null)
  {
    NumericCellStart(context, sortValue, classes);
    if (bar is { } width)
    {
      context.Write("<span class=\"bar\" aria-hidden=\"true\" style=\"width:");
      context.Write(Invariant(Math.Clamp(width, 0, 100)));
      context.Write("%\"></span>");
    }
    context.Text(display);
    context.Write("</td>");
  }

  /// <summary>A numeric sort key stays exact even where JavaScript's Number would round the value.</summary>
  private static void NumericCellStart(RenderContext context, long sortValue, string classes = "num")
  {
    context.Write("<td class=\"");
    context.Write(classes);
    context.Write("\" data-sort=\"");
    context.Attribute(sortValue.ToString(CultureInfo.InvariantCulture));
    context.Write("\">");
  }

  private static void BreakdownTable(IReadOnlyList<RaidBreakdownRow> rows, string unit, RenderContext context, string? contributorBand)
  {
    if (rows.Count == 0)
    {
      context.Write("<p class=\"empty\">Nothing in this selection.</p>\n");
      return;
    }

    var writer = context.Writer;
    writer.Write("<table class=\"compact\">\n<thead><tr><th scope=\"col\">Name</th>");
    Header(context, unit, "num");
    Header(context, "%", "num");
    Header(context, unit == "Heal" ? "# Heals" : "# Hits", "num");
    Header(context, unit == "Heal" ? "Max Heal" : "Max Hit", "num");
    writer.Write("</tr></thead>\n<tbody>\n");

    for (var i = 0; i < rows.Count; i++)
      BreakdownRow(rows[i], context, 0, contributorBand is null ? null : ContributorBreakdownId(contributorBand, i));

    writer.Write("</tbody>\n</table>\n");
  }

  private static void BreakdownRow(RaidBreakdownRow row, RenderContext context, int depth, string? id = null)
  {
    var writer = context.Writer;
    writer.Write("<tr class=\"");
    writer.Write(row.IsGroup ? "group" : "leaf");
    if (id is not null)
    {
      writer.Write("\" id=\"");
      context.Attribute(id);
    }
    writer.Write("\"><td class=\"name depth");
    writer.Write(Number(depth));
    writer.Write('"');
    if (row.Type is not null)
    {
      writer.Write(" title=\"");
      context.Attribute(row.Type);
      writer.Write('"');
    }

    writer.Write('>');
    context.Text(row.Name);
    writer.Write("</td>");
    Cell(context, row.Total, Number(row.Total));
    PercentCell(context, row.Percent);
    Cell(context, row.Hits, Number(row.Hits));
    Cell(context, row.Max, Number(row.Max));
    writer.Write("</tr>\n");

    foreach (var child in row.Children) BreakdownRow(child, context, depth + 1);
  }

  // ---------------------------------------------------------------- words and numbers

  private static (string Total, string Rate, string ScaledRate) LaneWords(RaidReportLane lane) => lane switch
  {
    RaidReportLane.Damage or RaidReportLane.Tanking => ("Damage", "DPS", "SDPS"),
    RaidReportLane.Healing => ("Healing", "HPS", "SHPS"),
    _ => throw new ArgumentOutOfRangeException(nameof(lane), lane, null)
  };

  private static string ClassWords(RaidPlayerReport player)
  {
    if (player.ClassContexts.Count <= 1) return player.ClassName ?? string.Empty;
    return string.Join(" / ", player.ClassContexts);
  }

  private static string PaneId(RaidSummarySection section) => section.Lane switch
  {
    RaidReportLane.Damage => DamagePaneId,
    RaidReportLane.Healing => HealingPaneId,
    RaidReportLane.Tanking => TankingPaneId,
    _ => throw new ArgumentOutOfRangeException(nameof(section), section.Lane, null)
  };

  private static string ClassAnchor(RaidSpellClassGroup group) => "spell-" + RaidReportId.SectionKey(group.ClassName);

  /*
   * A raid night's selection can be twenty thousand fight lives across hundreds of encounters, and this line is a summary, not
   * the appendix: past a handful of names it says how many there were and points at the Fight List, which carries every life.
   * An operator scanning the top of the file wants "what did I export", not a paragraph running off the screen.
   */
  private static string EncounterWords(IReadOnlyList<RaidReportFight> fights)
  {
    var names = fights.Select(fight => fight.Name).Distinct().ToList();
    if (names.Count == 0) return "(none)";
    if (names.Count <= NamedEncounters) return string.Join(", ", names);

    return string.Join(", ", names.Take(NamedEncounters)) + " \u2026 ("
           + Number(names.Count) + " different encounters, every one listed under Fight List)";
  }

  private static string ClockRange(RaidReportData data) =>
    $"{Stamp(data.FromTime)} \u2192 {Stamp(data.ToTime)}";

  private static string ShortClockRange(RaidReportData data)
  {
    if (!double.IsFinite(data.FromTime) || !double.IsFinite(data.ToTime)) return string.Empty;
    var from = DateUtil.FromDotNetSeconds(data.FromTime);
    var to = DateUtil.FromDotNetSeconds(data.ToTime);
    return from.Date == to.Date
      ? $"{from.ToString("MMM d, yyyy HH:mm", CultureInfo.InvariantCulture)}–{to.ToString("HH:mm", CultureInfo.InvariantCulture)}"
      : $"{from.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}–{to.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}";
  }

  /// <summary>Log-clock text for a report, culture-free. The log's own wall clock is the truth the reader can check.</summary>
  private static string Stamp(double seconds)
  {
    if (double.IsNaN(seconds) || double.IsInfinity(seconds)) return string.Empty;
    return DateUtil.FromDotNetSeconds(seconds).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
  }

  private static string Duration(double seconds)
  {
    if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds <= 0) return "0s";
    var span = TimeSpan.FromSeconds(seconds);
    return span.TotalHours >= 1
      ? ((int)span.TotalHours).ToString(CultureInfo.InvariantCulture) + "h " + span.Minutes.ToString(CultureInfo.InvariantCulture) + "m"
      : span.Minutes.ToString(CultureInfo.InvariantCulture) + "m " + span.Seconds.ToString(CultureInfo.InvariantCulture) + "s";
  }

  private static string Number(long value) => value.ToString("N0", CultureInfo.CurrentCulture);

  private static string Number(int value) => value.ToString("N0", CultureInfo.CurrentCulture);

  /// <summary>`1 row` and `69 rows`. A rail that counts things has to say so in the right number, or the reader reads a typo as a bug.</summary>
  private static string Count(int value, string singular, string plural) => $"{Number(value)} {(value == 1 ? singular : plural)}";

  private static string Number(uint value) => value.ToString("N0", CultureInfo.CurrentCulture);

  /// <summary>SVG coordinates: always invariant, always short. A culture with a comma decimal separator would break the path.</summary>
  private static string Invariant(double value) => Math.Round(value, 2).ToString("0.##", CultureInfo.InvariantCulture);

  // ---------------------------------------------------------------- the one writer that touches text

  /*
   * `Text` is for element content and `Attribute` for attribute values; both encode. There is deliberately no way to write a
   * raw string through here — a report is opened by other people, and every character in it came from a log file.
   *
   * The context also answers the two questions this layout asks constantly: does a name have a breakdown at all (a link may not
   * promise one that is not in the file), and which class words are worth offering as filter options.
   */
  private sealed class RenderContext
  {
    /*
     * Every non-empty breakdown each name has, in board order. Ordered on purpose: a surface offering "the first one" must offer
     * the same table every time the file is opened. Six entries at most per name, so membership is a scan, not a hash.
     */
    private readonly Dictionary<string, List<string>> _anchors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RaidPlayerReport> _pages = new(StringComparer.Ordinal);

    private readonly Dictionary<string, List<string>> _deathIdsByPlayer = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Key, RaidReportLane Lane), bool> _boardRows = new();

    internal RenderContext(TextWriter writer, RaidReportData data, CancellationToken stop)
    {
      Writer = writer;
      Stop = stop;

      for (var i = 0; i < data.Deaths.Count; i++)
      {
        var key = RaidReportId.PlayerKey(data.Deaths[i].Name);
        if (!_deathIdsByPlayer.TryGetValue(key, out var ids)) _deathIdsByPlayer[key] = ids = [];
        ids.Add(DeathId(i));
      }

      foreach (var lane in new[] { RaidReportLane.Damage, RaidReportLane.Healing, RaidReportLane.Tanking })
      {
        foreach (var row in (lane == RaidReportLane.Damage ? data.Damage : lane == RaidReportLane.Healing ? data.Healing : data.Tanking).Rows)
        {
          if (row.PlayerKey is null) continue;
          _boardRows[(row.PlayerKey, lane)] = true;
        }
      }

      foreach (var page in data.Players)
      {
        _pages[page.Key] = page;

        /*
         * Every non-empty breakdown this name has, so an action can refuse to link at a table that is not in the file.
         */
        var suffixes = new List<string>();
        foreach (var lane in new[] { RaidReportLane.Damage, RaidReportLane.Healing, RaidReportLane.Tanking })
        {
          foreach (var group in LaneGroups(lane, page))
          {
            if (group.Rows.Count > 0) suffixes.Add(group.AnchorSuffix);
          }
        }

        if (suffixes.Count > 0) _anchors[page.Key] = suffixes;
      }
    }

    internal TextWriter Writer { get; }
    internal CancellationToken Stop { get; }

    internal RaidPlayerReport? PageOf(string? key) => key is not null && _pages.TryGetValue(key, out var page) ? page : null;

    internal bool HasBoardRow(string key, RaidReportLane lane) => _boardRows.ContainsKey((key, lane));

    internal string? DamageBandOf(string? key) => key is not null && HasBoardRow(key, RaidReportLane.Damage)
      && _anchors.TryGetValue(key, out var anchors) && anchors.Contains("-damage") ? BandId(key, RaidReportLane.Damage) : null;

    internal void WriteSpecials(RaidReportRow row)
    {
      if (row.Specials is not { Length: > 0 } codes) return;
      if (row.PlayerKey is null || !_deathIdsByPlayer.TryGetValue(row.PlayerKey, out var ids))
      {
        Text(codes);
        return;
      }

      var start = 0;
      for (var i = 0; i < ids.Count; i++)
      {
        var next = codes.IndexOf('X', start);
        if (next < 0) break;
        Text(codes[start..next]);
        Write("<a href=\"#");
        Attribute(ids[i]);
        Write("\" title=\"Open Death Log\" aria-label=\"");
        Attribute($"X: Death {i + 1} for {row.Name}");
        Write("\">X</a>");
        start = next + 1;
      }
      Text(codes[start..]);
    }

    /*
     * A cross-pane action into ONE named breakdown, offered only when that table is actually in the file - never a different
     * group's fallback, and never a promise a forwarded file cannot keep. The label names both halves of the gesture: what it
     * shows and which board it lands on, because the target may sit under another pane's row.
     */
    internal void GroupAction(string? key, string suffix, string label)
    {
      if (key is null || !_anchors.TryGetValue(key, out var suffixes) || !suffixes.Contains(suffix)) return;
      var destination = HasBoardRow(key, LaneOwning(suffix)) ? LaneOwning(suffix).ToString() : "Players";

      Writer.Write(" <a class=\"group-action\" href=\"#");
      Attribute(key + suffix);
      Writer.Write("\" title=\"");
      Attribute($"{label} in {destination}");
      Writer.Write("\" aria-label=\"");
      Attribute($"{label} in {destination}");
      Writer.Write("\">");
      Text(label);

      // The travelling mark rides on CSS, so print drops it with the rest of the decoration and it cannot read as a value.
      Writer.Write("<span class=\"to-band\" aria-hidden=\"true\"></span></a>");
    }

    /// <summary>Fixed markup from this file only. Data NEVER goes through here — it goes through <see cref="Text"/>.</summary>
    internal void Write(string markup) => Writer.Write(markup);

    internal void Text(string? value) => Writer.Write(HtmlEncoder.Default.Encode(value ?? string.Empty));

    /*
     * HtmlEncoder escapes `<`, `>`, `&`, `"` and `'` (plus every non-ASCII code point as an entity), which is what an
     * unquoted-quote-carrying name needs before it sits between quotes. A separate encoder would be one more thing to
     * get wrong; this one is the platform's own.
     */
    internal void Attribute(string? value) => Writer.Write(HtmlEncoder.Default.Encode(value ?? string.Empty));
  }

  /*
   * Fixed code only. Nothing below ever receives a name, a spell or a title: the data is read out of the DOM by selectors, so a
   * log line cannot reach a script position. Table sorting compares `data-sort` as BigInt when it is a plain integer, because
   * damage totals are wider than JavaScript's exact double range.
   *
   * Four jobs, each an enhancement of markup that already reads without it:
   *   - one pane on screen, chosen by the rail or by any link whose target sits inside a pane;
   *   - a row's name button opens (or closes) the band of breakdowns underneath it;
   *   - sortable tables that move a row AND its band, so a sorted board never separates a number from its detail;
   *   - per-pane name/class filters and the matrix's spell/actor boxes, which hide rows with `hidden`.
   * Printing opens every disclosure first (a closed one prints only its summary line, so the paper must not depend on what the
   * operator happened to leave collapsed) and afterprint puts their own view back.
   */
  private const string Script = """
    (function () {
      'use strict';
      var body = document.body;
      body.classList.add('js');

      function each(list, action) { Array.prototype.forEach.call(list, action); }

      var panes = document.querySelectorAll('main > .pane');
      var rail = document.querySelectorAll('.rail a');
      var resetFilters = new Map();
      var focusBoardSwitch = false;

      var themes = document.querySelectorAll('.theme-toggle');
      each(themes, function (theme) {
        theme.addEventListener('click', function () {
          var dark = document.documentElement.dataset.theme !== 'dark';
          document.documentElement.dataset.theme = dark ? 'dark' : 'light';
          each(themes, function (toggle) { toggle.setAttribute('aria-pressed', String(dark)); });
        });
        theme.hidden = false;
      });

      var more = document.querySelector('.more');
      var popovers = document.querySelectorAll('.raid-details, .more, .columns');
      document.addEventListener('click', function (event) {
        each(popovers, function (detail) { if (!detail.contains(event.target)) detail.open = false; });
        if (event.target.closest('.more a')) {
          more.open = false;
          more.querySelector('summary').focus({ preventScroll: true });
        }
      });
      document.addEventListener('keydown', function (event) {
        if (event.key !== 'Escape') return;
        var detail = event.target.closest('.raid-details[open], .more[open], .columns[open]');
        if (!detail) return;
        detail.open = false;
        detail.querySelector('summary').focus();
      });

      function show(pane) {
        each(panes, function (other) { other.hidden = other !== pane; });
        var destination = '#' + (pane.dataset.rail || pane.id);
        each(rail, function (link) {
          var on = link.getAttribute('href') === destination;
          if (on) { link.setAttribute('aria-current', 'page'); } else { link.removeAttribute('aria-current'); }
        });
        more.classList.toggle('current', !!more.querySelector('[aria-current]'));
      }

      function bandOf(row) {
        var id = row.getAttribute('data-band');
        return id ? document.getElementById(id) : null;
      }

      function eachContributor(row, action) {
        for (var item = row.nextElementSibling; item && item.classList.contains('contributor'); item = item.nextElementSibling) {
          action(item);
        }
      }

      function openBand(row, open) {
        var band = bandOf(row);
        if (!band || band.hidden) return;
        row.classList.toggle('expanded', open);
        band.classList.toggle('open', open);
        each(band.querySelectorAll('details'), function (detail) { detail.open = open; });
        var button = row.querySelector('.expander');
        if (button) button.setAttribute('aria-expanded', String(open));
      }

      function fromHash() {
        var target = document.getElementById(location.hash.slice(1));
        var pane = target && target.closest('.pane');
        show(pane || panes[0]);
        // The switch that was clicked is now hidden; keep focus in the visible switch instead.
        var activeSwitch = focusBoardSwitch && pane && pane.querySelector('.board-views [aria-current]');
        focusBoardSwitch = false;
        if (!pane || target === pane) {
          window.scrollTo(0, 0);
          if (activeSwitch) activeSwitch.focus({ preventScroll: true });
          return;
        }

        var band = target.closest('tr.detail');
        var owner = band && band.previousElementSibling;
        while (owner && owner.classList.contains('contributor')) owner = owner.previousElementSibling;
        if (owner && bandOf(owner) === band) {
          // A link to a filtered row clears only that destination pane's filters.
          if (owner.hidden && resetFilters.has(pane)) resetFilters.get(pane)();
          openBand(owner, true);
        }

        // A pane link selects the pane; only a link to a disclosure or its contents opens it.
        var detail = target.closest('details');
        if (detail) detail.open = true;
        if (pane.id === 'deaths' && owner) {
          // Bring the victim row below the sticky headers without pushing the Death Log toolbar offscreen.
          var scroll = owner.closest('.scroll');
          scroll.scrollTop += owner.getBoundingClientRect().top - scroll.getBoundingClientRect().top
            - scroll.clientTop - owner.closest('table').tHead.offsetHeight;
          window.scrollTo(0, 0);
          owner.querySelector('.expander').focus({ preventScroll: true });
        } else target.scrollIntoView({ block: 'start' });
      }

      // A link to the current fragment will not raise hashchange, even if its band was closed since the last visit.
      document.addEventListener('click', function (event) {
        if (event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
        var link = event.target.closest('a[href^="#"]');
        if (!link) return;
        if (link.closest('.board-views')) focusBoardSwitch = true;
        if (link.hash !== location.hash) return;
        event.preventDefault();
        fromHash();
      });
      window.addEventListener('hashchange', fromHash);

      each(document.querySelectorAll('.contributors-toggle'), function (button) {
        button.disabled = false;
        button.addEventListener('click', function () {
          var open = button.getAttribute('aria-expanded') !== 'true';
          button.setAttribute('aria-expanded', String(open));
          eachContributor(button.closest('tr.row'), function (row) { row.classList.toggle('open', open); });
        });
      });

      each(document.querySelectorAll('tr.row[data-band] .expander'), function (button) {
        button.hidden = false;
        button.disabled = false;
        button.addEventListener('click', function () {
          var row = button.closest('tr.row');
          openBand(row, !row.classList.contains('expanded'));
        });
      });

      // Sorting moves a row together with its contributors and breakdown.
      function groupsOf(tableBody) {
        var out = [];
        each(tableBody.rows, function (row) {
          if (row.classList.contains('row')) out.push([row]);
          else if (row.matches('.contributor, .detail') && out.length) out[out.length - 1].push(row);
        });
        return out;
      }

      function sortKey(header, row) {
        var cell = row.cells[header.cellIndex];
        if (!cell) return '';
        return header.classList.contains('name') && row.dataset.name
          ? row.dataset.name : (cell.getAttribute('data-sort') || cell.textContent.trim());
      }

      each(document.querySelectorAll('table.sortable'), function (table) {
        var tableBody = table.tBodies[0];
        if (!tableBody) return;
        var headers = table.tHead ? table.tHead.querySelectorAll('th.sort') : [];

        each(headers, function (header) {
          header.tabIndex = 0;
          header.addEventListener('click', function (event) { if (!event.target.closest('a')) sort(header); });
          header.addEventListener('keydown', function (event) {
            if (event.target !== header) return;
            if (event.key === 'Enter' || event.key === ' ' || event.key === 'Spacebar') { event.preventDefault(); sort(header); }
          });
        });

        function sort(header) {
          var prior = header.getAttribute('aria-sort');
          var up = prior === 'descending' || ((!prior || prior === 'none') && !header.classList.contains('num'));
          each(headers, function (other) { other.removeAttribute('aria-sort'); });
          header.setAttribute('aria-sort', up ? 'ascending' : 'descending');

          var order = groupsOf(tableBody);
          order.forEach(function (group, index) { group.index = index; });

          function compare(a, b) {
            var left = sortKey(header, a[0]), right = sortKey(header, b[0]);
            var result;
            if (/^-?[0-9]+$/.test(left) && /^-?[0-9]+$/.test(right)) {
              var bl = BigInt(left), br = BigInt(right);
              result = bl < br ? -1 : (bl > br ? 1 : 0);
            } else {
              result = String(left).localeCompare(String(right));
            }
            if (result === 0 && table.classList.contains('summary-board')) {
              // Keep the original rank as the tie-break in either direction, independent of previous sorts.
              return Number(a[0].cells[0].dataset.sort) - Number(b[0].cells[0].dataset.sort);
            }
            return result === 0 ? a.index - b.index : (up ? result : -result);
          }

          order.sort(compare);

          /*
           * Move the body out of the document, re-order it, and put it back once. Appending rows to an ATTACHED tbody cost
           * 2.8 seconds on a 12,807-row Fight List (every move repaints the table); detached, the same ordering takes 6 ms.
           */
          var host = tableBody.parentNode, after = tableBody.nextSibling;
          host.removeChild(tableBody);
          order.forEach(function (group) { group.forEach(function (row) { tableBody.appendChild(row); }); });
          host.insertBefore(tableBody, after || null);
          table.dispatchEvent(new Event('sortchange'));
        }
      });

      // Rank, name, rate and amount stay. Use the same breakpoint as the compact stylesheet.
      var compact = window.matchMedia('(max-width: 800px)');
      var layoutColumns = [];
      each(document.querySelectorAll('.summary-board'), function (table) {
        var host = table.parentElement;
        var pane = table.closest('.pane');
        var columns = pane.querySelectorAll('[data-column]');
        var note = pane.querySelector('.sort-note');
        var choices = new Map();
        var rows = table.tBodies[0].querySelectorAll('tr.row, tr.contributor');
        var bands = table.tBodies[0].querySelectorAll('tr.detail > td');
        var header = table.tHead.rows[0];

        function layout(print) {
          var shown = header.cells.length;
          each(columns, function (option) {
            var i = Number(option.dataset.column);
            var visible = print || (choices.has(i) ? choices.get(i) : !compact.matches);
            option.checked = visible;
            header.cells[i].hidden = !visible;
            each(rows, function (row) { row.cells[i].hidden = !visible; });
            if (!visible) shown--;
          });
          each(bands, function (cell) { cell.colSpan = shown; });
          var showingOptional = shown > header.cells.length - columns.length;
          host.classList.toggle('compact-columns', !print && compact.matches && !showingOptional);
          describeSort();
        }

        function describeSort() {
          var active = header.querySelector('th[aria-sort][hidden]');
          note.hidden = !active;
          note.textContent = active ? 'Sorted by ' + active.textContent.trim() + ' (' + active.getAttribute('aria-sort') + ')' : '';
        }
        table.addEventListener('sortchange', describeSort);

        // Use page scrolling unless the visible columns actually need their own horizontal scrollbar.
        if (typeof ResizeObserver === 'function') {
          var size = new ResizeObserver(function () {
            if (!beforePrint) host.classList.toggle('wide-table', table.offsetWidth > host.offsetWidth);
          });
          size.observe(host);
          size.observe(table);
        }

        each(columns, function (option) {
          option.addEventListener('change', function () {
            choices.set(Number(option.dataset.column), option.checked);
            layout(false);
          });
        });
        layoutColumns.push(layout);
        layout(false);
      });
      compact.addEventListener('change', function () {
        if (!beforePrint) layoutColumns.forEach(function (layout) { layout(false); });
      });

      // Filter only the board's own rows; a spell matrix has its own search and no pane-wide filter.
      each(panes, function (pane) {
        var tools = pane.querySelector('.tools');
        var table = pane.querySelector('table.board');
        if (!tools || !table) return;
        var search = tools.querySelector('[data-filter="name"]');
        var klass = tools.querySelector('[data-filter="class"]');
        var count = tools.querySelector('[data-role="filter-count"]');
        var clear = tools.querySelector('.clear-filters');
        var allRows = count.textContent;
        tools.hidden = false;

        function apply() {
          var query = search.value.trim().toLowerCase();
          var want = klass ? klass.value : '';
          var shown = 0, total = 0;
          each(table.tBodies[0].rows, function (row) {
            if (!row.classList.contains('row')) return;
            total++;
            var name = row.getAttribute('data-name') || row.cells[0].textContent.trim().toLowerCase();
            var keep = name.includes(query) && (!want || row.getAttribute('data-class') === want);
            var band = bandOf(row);
            if (band) {
              if (!keep && !band.hidden) openBand(row, false);
              band.hidden = !keep;
            }
            row.hidden = !keep;
            eachContributor(row, function (contributor) { contributor.hidden = !keep; });
            if (keep) shown++;
          });
          var filtered = !!(query || want);
          count.classList.toggle('filtered', filtered);
          count.textContent = filtered ? (shown ? shown + ' of ' + total + ' rows' : 'No matches') : allRows;
          clear.hidden = !filtered;
        }

        search.addEventListener('input', apply);
        if (klass) klass.addEventListener('change', apply);
        function reset() {
          search.value = '';
          if (klass) klass.value = '';
          apply();
        }
        resetFilters.set(pane, reset);
        clear.addEventListener('click', function () { reset(); search.focus(); });
      });
      fromHash();

      each(document.querySelectorAll('.matrix-search'), function (search) {
        var table = search.parentNode.querySelector('table');
        var spells = search.querySelector('.spell-search');
        var players = search.querySelector('.actor-search');
        if (!table || !spells || !players) return;
        var actorHeaders = table.querySelectorAll('th.actor');
        search.hidden = false;
        spells.addEventListener('input', function () {
          var query = spells.value.trim().toLowerCase();
          each(table.tBodies[0].rows, function (row) { row.hidden = !row.cells[0].textContent.toLowerCase().includes(query); });
        });
        players.addEventListener('input', function () {
          var query = players.value.trim().toLowerCase();
          var rows = Array.prototype.slice.call(table.tBodies[0].rows);
          each(actorHeaders, function (cell) {
            var hide = !cell.querySelector('.actor-name').textContent.toLowerCase().includes(query);
            cell.hidden = hide;
            rows.forEach(function (row) { row.cells[cell.cellIndex].hidden = hide; });
          });
        });
      });

      each(document.querySelectorAll('figure.chart'), function (figure) {
        var lines = [];
        each(figure.querySelectorAll('.series-toggle'), function (toggle) {
          var path = figure.querySelector('path.series[data-series="' + toggle.dataset.series + '"]');
          if (!path) return;
          lines.push({ toggle: toggle, path: path, peak: BigInt(path.dataset.peak) });
          toggle.disabled = false;
        });
        if (!lines.length) return;

        var axis = figure.querySelector('.rate-axis');
        var ticks = axis.querySelectorAll('text');
        var empty = figure.querySelector('.chart-empty');
        figure.addEventListener('change', function () {
          var highest = null;
          lines.forEach(function (line) {
            line.path.setAttribute('visibility', line.toggle.checked ? 'visible' : 'hidden');
            if (line.toggle.checked && (!highest || line.peak > highest.peak)) highest = line;
          });
          axis.setAttribute('visibility', highest ? 'visible' : 'hidden');
          empty.setAttribute('visibility', highest ? 'hidden' : 'visible');
          if (!highest) return;

          each(ticks, function (label, tick) { label.textContent = highest.path.getAttribute('data-tick-' + tick); });
          lines.forEach(function (line) {
            if (!line.toggle.checked) return;
            var scale = Number(line.peak) / Number(highest.peak);
            line.path.setAttribute('transform', 'scale(1 ' + scale + ')');
          });
        });
      });

      // A closed disclosure prints as its summary line, so print opens them all and afterprint restores the screen.
      var beforePrint = null;
      window.addEventListener('beforeprint', function () {
        if (beforePrint) return;
        beforePrint = [];
        each(document.querySelectorAll('details'), function (detail) { beforePrint.push(detail.open); detail.open = true; });
        layoutColumns.forEach(function (layout) { layout(true); });
      });
      window.addEventListener('afterprint', function () {
        if (!beforePrint) return;
        var details = document.querySelectorAll('details');
        for (var i = 0; i < details.length && i < beforePrint.length; i++) details[i].open = beforePrint[i];
        beforePrint = null;
        layoutColumns.forEach(function (layout) { layout(false); });
      });
    })();
    """;
}
