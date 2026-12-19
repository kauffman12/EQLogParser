#nullable enable annotations

using System.Globalization;

namespace EQLogParser;

internal static partial class RaidReportHtmlWriter
{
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
        // Blank cells sort as zero without showing a count.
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

  // Keep every selected life; only the rounded HP cell needs a separate sort key.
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

  // The same column count supplies the header and the detail span.
  private static readonly (string Word, string Classes)[] PlayerColumns =
  [
    ("Name", "name sort"),
    ("Class", "class sort"),
    ("Damage Dealt", "num sort"),
    ("Damage Taken", "num sort"),
    ("Healing Done", "num sort"),
    ("Healing Received", "num sort")
  ];

  // Include participants with no summary row, such as players who only received healing.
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

    // Link only positive totals to this column's own breakdown.
    if (value > 0) context.GroupAction(player.Key, anchorSuffix, "Breakdown");
    writer.Write("</td>");
  }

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
}
