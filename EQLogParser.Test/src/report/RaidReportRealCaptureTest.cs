using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace EQLogParser;

/*
 * The report's accounting, asserted over a capture no fixture reaches. Gated on EQLP_REPORT_CAPTURE=<log>
 * (add EQLP_EMU=1 for an emu-shaped log) because two things here need real volume and real charm custody:
 *
 *   - the raid chart line must equal its lane's own grand total, and a hidden charm row is the only way a summed walk
 *     can disagree with a board. No fixture has a charm-flipped life with damage on both sides;
 *   - a table that adds to a different number than its own headline is the report's worst failure, because the file is
 *     forwarded to people who cannot ask it where a number came from.
 *
 * It also prints what a run costs and how big the file is, which is where docs/DesignNotes.md gets its measurements.
 */
[TestClass]
public sealed class RaidReportRealCaptureTest
{
    [TestMethod]
    public void RealCapture_EveryLaneAddsToItsOwnHeadline()
    {
        var capture = Environment.GetEnvironmentVariable("EQLP_REPORT_CAPTURE");
        if (string.IsNullOrEmpty(capture)) Assert.Inconclusive("set EQLP_REPORT_CAPTURE=<log> to run this over a real capture");
        if (!File.Exists(capture)) Assert.Inconclusive($"no such file: {capture}");

        var run = PipelineHarness.RunFileDerived(capture);
        ClassificationRules.Apply(run.Facts, run.Timeline, run.HealFacts);

        var index = new FightFactIndex(run.Timeline);
        var fights = FightProjection.Build(run.Facts, run.Timeline, index.OnFact);
        var selected = fights.Where(fight => !fight.RaidPet).OrderBy(fight => fight.BeginTime).ThenBy(fight => fight.Id).ToList();
        if (selected.Count == 0) Assert.Inconclusive("the capture derived no fight lives");

        var freeze = Stopwatch.GetTimestamp();
        var preparation = new RaidReportPreparation(selected, fights, index, run.Facts, run.HealFacts, run.Timeline,
            RaidReportOptions.Capture(0), default);
        var materialize = Stopwatch.GetTimestamp();
        var scope = preparation.Materialize(default);
        var hidden = CharmPetRows.WithHiddenPets(selected, fights);
        Assert.AreEqual(hidden.Count(fight => index.HasDamage(fight) || index.HasTanking(fight)), scope.Input.Fights.Count);
        Console.WriteLine($"[report] freeze {Stopwatch.GetElapsedTime(freeze, materialize).TotalMilliseconds:N0} ms, "
            + $"materialize {Stopwatch.GetElapsedTime(materialize).TotalMilliseconds:N0} ms");

        var prepare = Stopwatch.GetTimestamp();
        var data = RaidReportBuilder.Build(new RaidReportRequest(scope, "measurement"))
                   ?? throw new AssertFailedException("the capture produced no report");
        var buildMs = Stopwatch.GetElapsedTime(prepare).TotalMilliseconds;

        Console.WriteLine($"[report] {Path.GetFileName(capture)}: lives {selected.Count:N0} (charm rows added {hidden.Count - selected.Count}), "
            + $"participants {data.Players.Count:N0}, spell classes {data.SpellClasses.Count:N0}");

        foreach (var lane in new[] { data.Damage, data.Healing, data.Tanking })
        {
            var rows = lane.Rows.Sum(row => row.Total);
            Console.WriteLine($"[report]   {lane.Title}: rows {lane.Rows.Count:N0}, headline {lane.GrandTotal:N0}, sum of rows {rows:N0}, "
                + $"chart {lane.Chart?.Series.Count ?? 0} lines (max {(lane.Chart?.Series.Max(series => series.Points.Count) ?? 0):N0} points), raid line "
                + (lane.RaidChart is null ? "none" : $"{lane.RaidChart.Series[0].Points.Count:N0} points"));

            Assert.AreEqual(lane.GrandTotal, rows, $"{lane.Title}: the table does not add to its own headline");
            if (lane.RaidChart is not null)
                Assert.AreEqual(lane.GrandTotal, lane.RaidChart.Series[0].TotalAmount, $"{lane.Title}: the raid chart line is not the lane total");
        }

        var write = Stopwatch.GetTimestamp();
        using var buffer = new StringWriter();
        RaidReportHtmlWriter.Write(buffer, data);
        var bytes = new System.Text.UTF8Encoding(false).GetByteCount(buffer.ToString());
        Console.WriteLine($"[report] build {buildMs:N0} ms, write {Stopwatch.GetElapsedTime(write).TotalMilliseconds:N0} ms, "
            + $"file {bytes / 1024.0 / 1024.0:N2} MB");
    }
}
