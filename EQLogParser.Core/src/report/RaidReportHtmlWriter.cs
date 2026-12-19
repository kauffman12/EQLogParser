#nullable enable annotations

using System.Globalization;
using System.Text.Encodings.Web;

namespace EQLogParser;

// Render frozen board results. Route untrusted text through RenderContext.Text or Attribute.
// Keep the document readable without script. See docs/DesignNotes.md → "The HTML raid report is one file, and its numbers are the boards' own".
internal static partial class RaidReportHtmlWriter
{
  private const int NamedEncounters = 6;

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
    context.Write(RaidReportScript.Source);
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

  // Style the typed combined row, never a name that merely ends in +Pets.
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

  // Put help in the header tooltip so the column keeps one click target for sorting.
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

  // Hide controls until the script wires them; tables remain readable.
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

  // Limit the caption to a few names; the Fight List carries every life.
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

  // Use the log clock and a sortable format.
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

  private static string Count(int value, string singular, string plural) => $"{Number(value)} {(value == 1 ? singular : plural)}";

  private static string Number(uint value) => value.ToString("N0", CultureInfo.CurrentCulture);

  // SVG coordinates use invariant formatting regardless of the report's locale.
  private static string Invariant(double value) => Math.Round(value, 2).ToString("0.##", CultureInfo.InvariantCulture);

  // ---------------------------------------------------------------- the one writer that touches text

  // Index rendered targets so links only point to breakdowns present in this report.
  private sealed class RenderContext
  {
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

    // The accessible label names the requested breakdown and its destination pane.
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

    /// <summary>Writes trusted markup only; use Text or Attribute for data.</summary>
    internal void Write(string markup) => Writer.Write(markup);

    internal void Text(string? value) => Writer.Write(HtmlEncoder.Default.Encode(value ?? string.Empty));

    internal void Attribute(string? value) => Writer.Write(HtmlEncoder.Default.Encode(value ?? string.Empty));
  }
}
