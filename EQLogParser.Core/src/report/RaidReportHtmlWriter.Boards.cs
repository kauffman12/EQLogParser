#nullable enable annotations

using System.Globalization;

namespace EQLogParser;

internal static partial class RaidReportHtmlWriter
{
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

  private readonly record struct BreakdownGroup(string Heading, string AnchorSuffix, string Unit, string Icon,
    IReadOnlyList<RaidBreakdownRow> Rows);

  // A breakdown belongs to one lane. Players hosts it only when that lane has no row for the participant.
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

  // Cross-pane links name the board they open.
  private static RaidReportLane LaneOwning(string anchorSuffix) => anchorSuffix switch
  {
    "-damage" => RaidReportLane.Damage,
    "-healing" or "-targets" => RaidReportLane.Healing,
    "-tanking" or "-received" or "-received-spells" => RaidReportLane.Tanking,
    _ => throw new ArgumentOutOfRangeException(nameof(anchorSuffix), anchorSuffix, null)
  };

  private static string BandId(string playerKey, RaidReportLane lane) => playerKey + "-" + lane.ToString().ToLowerInvariant() + "-band";

  // A band follows its row and contributors so they sort together.
  // Reserve hidden for filters; printing can open collapsed bands without restoring filtered rows.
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
}
