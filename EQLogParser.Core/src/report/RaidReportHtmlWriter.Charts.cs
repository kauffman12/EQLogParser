#nullable enable annotations

using System.Globalization;
using System.Text;

namespace EQLogParser;

internal static partial class RaidReportHtmlWriter
{
  // A fixed SVG view box lets the browser scale axes and lines together.
  private const double ChartWidth = 640;
  private const double ChartHeight = 300;
  private const double PlotLeft = 58;
  private const double PlotRight = 12;
  private const double PlotTop = 14;
  private const double PlotBottom = 34;

  private const int InitiallyVisibleSeries = 3;
  private const int RateIntervals = 4;

  // Limit drawing points, not the totals behind the series.
  private const int MaxPointsPerSeries = 600;
  private const int ChartBucketCount = MaxPointsPerSeries / 4;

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

  /// <summary>Builds one SVG path with a subpath for each plotted run.</summary>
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
}
