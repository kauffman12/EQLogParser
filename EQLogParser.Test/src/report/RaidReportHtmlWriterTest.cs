using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

#nullable enable annotations

namespace EQLogParser;

/*
 * The renderer's half of the report, tested without a capture: a hand-built RaidReportData in, characters out.
 *
 * Three claims matter here and none of them is about layout.
 *
 *   1. **A log line cannot write markup.** Every name, spell and title in this fixture is hostile — a closing script tag,
 *      an img with an onerror, a quote that would escape an attribute. The report gets forwarded to other people and opened
 *      from disk, so this is the security boundary, and it is asserted on the emitted text rather than trusted.
 *   2. **No link is dead and no reference is external.** One file has to work offline in an email attachment: every href
 *      resolves to an id inside the same document, and nothing may reach for a network address, a font or a script.
 *   3. **The SVG is XML.** A malformed path attribute silently truncates a chart in the browser; XDocument.Parse fails here
 *      instead of producing a report with a blank box where the fight was.
 */
[TestClass]
public sealed class RaidReportHtmlWriterTest
{
    private const string HostileTitle = "</script><em>Killa</em> & Co";
    private const string HostileName = "<img src=x onerror=alert(1)>";
    private const string QuotedName = "Bob \"The\" Smith";
    private const string AmpersandSpell = "Hurricane of 'Blades' & Sleet";

    private static string Render(RaidReportData data)
    {
        var buffer = new StringWriter(new StringBuilder(64 * 1024));
        RaidReportHtmlWriter.Write(buffer, data);
        return buffer.ToString();
    }

    private static RaidReportData Sample(IReadOnlyList<RaidReportPoint>? chartPoints = null,
        IReadOnlyList<RaidSpellClassGroup>? spellClasses = null, RaidReportOptions? options = null, bool folded = false,
        IReadOnlyList<RaidReportSeries>? chartSeries = null, IReadOnlyList<RaidReportSeries>? tankChartSeries = null,
        bool groupView = false, IReadOnlyList<RaidReportDeath>? deaths = null, string specials = "DX") => new()
    {
        Title = HostileTitle,
        FightCount = 2,
        Fights =
        [
            RaidReportFight.From(new DerivedFight
            {
                Name = HostileName, Id = 1, BeginTime = 100, LastTime = 160,
                DamageToOwner = 23456, DamageByOwner = 8000, DamageTotal = 31456
            }),
            new RaidReportFight(QuotedName, 2, 300, 360)
        ],
        FromTime = 100,
        ToTime = 360,
        CombatSeconds = 120,
        FilterGroups = options?.FilterGroups() ?? [],
        Damage = new RaidSummarySection
        {
            Lane = RaidReportLane.Damage,
            Title = "Damage",
            GrandTotal = 1234567890123L,
            Rows =
            [
                new RaidReportRow
                {
                    Rank = 1, Name = folded ? HostileName + " +Pets" : HostileName, ClassName = "Wizard", IsPlayer = true,
                    PlayerKey = RaidReportId.PlayerKey(HostileName), Total = 1234567890123L,
                    Seconds = 60, Rate = 20576131502, RaidRate = 3429355250, PercentOfRaid = 100f,
                    Hits = 42, Max = 98765, BestSec = 43210, Average = 29394473574, CritRate = 23.81f, Specials = specials,
                    Group = groupView ? 4 : 0,
                    Contributors = folded ?
                    [
                        new RaidReportRow { Name = "DD", Total = 1234567890113L, Rate = 120 },
                        new RaidReportRow { Name = "Warder", Total = 10, Rate = 2 }
                    ] : []
                },
                new RaidReportRow { Rank = 2, Name = "A stone sentinel", Total = 10, Seconds = 5, Rate = 2, RaidRate = 1, PercentOfRaid = 0f }
            ],
            Chart = new RaidReportChart
            {
                Title = "Top 15 by damage dealt",
                UnitWord = "Damage dealt per second",
                FromTime = 100,
                ToTime = chartPoints is null ? 360 : chartPoints[^1].Time,
                WindowSeconds = 6,
                Series = chartSeries ??
                [
                    new RaidReportSeries
                    {
                        Name = HostileName,
                        PlayerKey = RaidReportId.PlayerKey(HostileName),
                        TotalAmount = 1234567890123L,
                        /*
                         * Two clusters three minutes apart. Inside a cluster the seconds are contiguous, so the line is one
                         * stroke; across the gap it must lift the pen rather than invent a climb nobody fought through.
                         */
                        Points = chartPoints ??
                        [
                            new RaidReportPoint(100, 500, 83), new RaidReportPoint(106, 480, 80),
                            new RaidReportPoint(300, 900, 150), new RaidReportPoint(306, 700, 116)
                        ]
                    }
                ]
            }
        },
        GroupView = groupView ? new RaidSummarySection
        {
            Lane = RaidReportLane.Damage, Title = "DPS Group View", GrandTotal = 1234567890123L,
            Rows =
            [
                new RaidReportRow
                {
                    Rank = 1, Group = 4, Name = "Raid Group 4", Total = 1234567890123L,
                    Contributors =
                    [
                        new RaidReportRow
                        {
                            Name = HostileName, PlayerKey = RaidReportId.PlayerKey(HostileName),
                            Group = 4, Total = 1234567890123L
                        }
                    ]
                }
            ]
        } : null,
        Healing = new RaidSummarySection
        {
            Lane = RaidReportLane.Healing,
            Title = "Healing",
            GrandTotal = 4000,
            Rows =
            [
                new RaidReportRow
                {
                    Rank = 1, Name = QuotedName, ClassName = "Cleric", IsPlayer = true,
                    PlayerKey = RaidReportId.PlayerKey(QuotedName), Total = 4000, Seconds = 30,
                    Rate = 133, RaidRate = 11, PercentOfRaid = 100f, Hits = 8, Max = 1500, Average = 500, CritRate = 37.5f,
                    Overhealing = 1500, OverhealingRate = 27.27f, PotentialHealing = 5500
                }
            ],
            Chart = null,
            Note = "Healing is counted over the selection's window, not per fight id."
        },
        Tanking = new RaidSummarySection
        {
            Lane = RaidReportLane.Tanking,
            Title = "Tanking",
            GrandTotal = 900,
            Rows =
            [
                new RaidReportRow
                {
                    Rank = 1, Name = QuotedName, ClassName = "Cleric", IsPlayer = true,
                    PlayerKey = RaidReportId.PlayerKey(QuotedName), Total = 900, Seconds = 30,
                    Rate = 30, RaidRate = 2, PercentOfRaid = 100f, Hits = 9, Max = 300,
                    Average = 100, BestSec = 400, ReceivedHealing = 4000
                }
            ],
            Chart = tankChartSeries is null ? null : new RaidReportChart
            {
                Title = "Top 15 by damage taken", UnitWord = "Damage taken per second", WindowSeconds = 6,
                FromTime = 100, ToTime = 360, Series = tankChartSeries
            }
        },
        Deaths = deaths ??
        [
            new RaidReportDeath(100, HostileName, QuotedName, $"{HostileName} has been slain!",
                [new RaidDeathActivity(99, RaidDeathEventType.Damage, QuotedName, AmpersandSpell, 98765)])
        ],
        SpellClasses = spellClasses ??
        [
            new RaidSpellClassGroup
            {
                ClassName = "Wizard",
                Players = [new RaidSpellColumn(HostileName, "Wizard"), new RaidSpellColumn(QuotedName, "Wizard")],
                Casts =
                [
                    new RaidSpellRow
                    {
                        Spell = AmpersandSpell, Total = 3, Interrupted = 1,
                        ByPlayer = new Dictionary<string, uint> { [HostileName] = 3 }
                    }
                ],
                Received = [],
                CastTotal = 3,
                ReceivedTotal = 0,
                InterruptedTotal = 1
            }
        ],
        Players =
        [
            new RaidPlayerReport
            {
                Key = RaidReportId.PlayerKey(QuotedName),
                Name = QuotedName,
                ClassName = "Cleric",
                ClassContexts = ["Cleric"],
                HealingDone = 4000,
                DamageTaken = 900,
                DamageDealt = [],
                DamageTakenBreakdown = [],
                HealingDoneBreakdown =
                [
                    new RaidBreakdownRow { Name = "Heal", Type = "Direct Heal", Total = 4000, Hits = 8, Max = 1500, Percent = 100f, Children = [] }
                ],
                Healers = [],
                ReceivedSpells = [],
            },
            new RaidPlayerReport
            {
                Key = RaidReportId.PlayerKey(HostileName),
                Name = HostileName,
                ClassName = "Wizard",
                ClassContexts = ["Wizard", "Magician"],
                DamageDone = 1234567890123L,
                HealingReceived = 4000,
                DamageDealt =
                [
                    new RaidBreakdownRow
                    {
                        Name = "DD", Type = "DD", IsGroup = true, Total = 1234567890123L, Hits = 40, Max = 98765, Percent = 100f,
                        Children =
                        [
                            new RaidBreakdownRow { Name = AmpersandSpell, Type = "DD", Total = 1234567890123L, Hits = 40, Max = 98765, Percent = 100f, Children = [] }
                        ]
                    }
                ],
                DamageTakenBreakdown = [],
                HealingDoneBreakdown = [],
                Healers =
                [
                    new RaidBreakdownRow { Name = QuotedName, Total = 4000, Hits = 8, Max = 1500, Percent = 100f, Children = [] }
                ],
                ReceivedSpells = [],
                Note = "This name took part in the report's numbers; the identity rules did not place it."
            }
        ]
    };

    [TestMethod]
    public void Write_HostileNamesNeverBecomeMarkup()
    {
        var html = Render(Sample());

        /*
         * A name may never OPEN an element or a tag anywhere in the file. The handler text itself survives inside an escaped
         * entity — that is what escaping means, and it is inert — so the assertion is about `<` reaching the DOM, not about
         * the word "onerror" being absent.
         */
        Assert.IsFalse(html.Contains("<img", StringComparison.Ordinal), "a player name opened an element");
        Assert.IsFalse(html.Contains("</script><em>", StringComparison.Ordinal), "the title closed the document's script element");

        // And they are present as TEXT, which is the point: escaping must not swallow the name.
        Assert.IsTrue(html.Contains("&lt;img src=x onerror=alert(1)&gt;", StringComparison.Ordinal), "the name is escaped, not dropped");
        Assert.IsTrue(html.Contains("&lt;/script&gt;&lt;em&gt;Killa&lt;/em&gt;", StringComparison.Ordinal), "the title is escaped, not dropped");
        Assert.IsTrue(html.Contains("&quot;", StringComparison.Ordinal) || html.Contains("&#34;", StringComparison.Ordinal),
            "a double quote inside a name is encoded wherever it sits");

        // One script element only, and it is the fixed one this file owns.
        Assert.AreEqual(1, CountOccurrences(html, "<script>"), "the report ships exactly its own fixed script");
        Assert.IsFalse(html.Contains("javascript:", StringComparison.Ordinal));
    }

    [TestMethod]
    public void Write_ReachesNothingOutsideTheFile()
    {
        var html = Render(Sample());

        StringAssert.Contains(html, "<!DOCTYPE html>");
        Assert.IsFalse(html.Contains("<link", StringComparison.OrdinalIgnoreCase), "no external stylesheet");
        Assert.IsFalse(html.Contains("<script src", StringComparison.OrdinalIgnoreCase), "no external script");
        Assert.IsFalse(html.Contains("@import", StringComparison.Ordinal), "no imported stylesheet");
        Assert.IsFalse(html.Contains("url(", StringComparison.Ordinal), "no fetched resource of any kind");

        // The only URL a report may contain is the SVG namespace on the element itself.
        foreach (var match in UrlsOutsideNamespaces(html))
        {
            Assert.Fail($"the report reaches for an outside address: {match}");
        }
    }

    [TestMethod]
    public void Write_DefaultsToLightBeforeAnyScriptRuns()
    {
        var html = Render(Sample());
        StringAssert.Contains(html, "<html lang=\"en\" data-theme=\"light\">");
        StringAssert.Contains(html, "class=\"theme-toggle desktop-theme\" aria-pressed=\"false\" hidden>Dark mode");
    }

    [TestMethod]
    [DataRow(0, true, true)]
    [DataRow(1, true, false)]
    [DataRow(2, false, true)]
    public void Write_RaidDetailsListsEverySettingWithItsCapturedStatus(int tanking, bool melee, bool nonMelee)
    {
        var damage = new MeterDamageFilter(true, false, false, true, false, true);
        var html = Render(Sample(options: new RaidReportOptions(tanking, damage, true, false)));
        var header = Regex.Match(html, "<header class=\"report\">[\\s\\S]*?</header>");
        Assert.IsTrue(header.Success);
        StringAssert.Contains(header.Value, "filters applied");
        Assert.IsFalse(Regex.IsMatch(header.Value, @"\bkinds?\b", RegexOptions.IgnoreCase));
        var panel = XElement.Parse(header.Value.Replace(" hidden>", " hidden=\"hidden\">", StringComparison.Ordinal));
        var groups = panel.Descendants("section").ToList();
        CollectionAssert.AreEqual(new[] { "Damage", "Healing", "Tanking" }, groups.Select(group => group.Element("h3")?.Value).ToArray());

        static string ReadStatus(XElement row) => $"{row.Element("dt")?.Value}: {row.Element("dd")?.Value}";
        static string Status(bool included) => included ? "Included" : "Excluded";
        var settings = groups.SelectMany(group => group.Descendants("dl").Elements("div")).Select(ReadStatus).ToArray();
        CollectionAssert.AreEqual(new[]
        {
            "Assassinate: Included", "Banes: Excluded", "Damage Shields: Excluded", "Finishing Blow: Included",
            "Headshots: Excluded", "Slay Undead: Included", "AoE Healing: Included", "Healing Swarm Pets: Excluded",
            $"Melee: {Status(melee)}", $"Non-Melee: {Status(nonMelee)}"
        }, settings);
    }

    [TestMethod]
    public void Write_NoExclusionIndicatorWhenEverythingIsIncluded()
    {
        var options = new RaidReportOptions(0, new MeterDamageFilter(true, true, true, true, true, true), true, true);
        var html = Render(Sample(options: options));
        Assert.DoesNotContain("filters applied", html);
        Assert.AreEqual(10, CountOccurrences(html, "</span>Included</dd>"));
    }

    [TestMethod]
    public void Write_EveryLinkLandsSomewhereInTheFile()
    {
        var html = Render(Sample());

        var ids = System.Text.RegularExpressions.Regex.Matches(html, "id=\"([^\"]+)\"")
            .Select(match => match.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);

        var hrefs = System.Text.RegularExpressions.Regex.Matches(html, "href=\"#([^\"]+)\"")
            .Select(match => match.Groups[1].Value)
            .ToList();

        Assert.IsTrue(hrefs.Count > 5, "this fixture should be exercising the links, not asserting on an empty page");
        foreach (var href in hrefs.Distinct(StringComparer.Ordinal))
        {
            Assert.IsTrue(ids.Contains(href), $"a link points at #{href}, which no element in this report carries");
        }

        // Names cannot be anchors, but their keys must be unique per name — two spellings, two pages.
        Assert.AreNotEqual(RaidReportId.PlayerKey(HostileName), RaidReportId.PlayerKey(QuotedName));
        Assert.AreEqual(RaidReportId.PlayerKey("Akor"), RaidReportId.PlayerKey("Akor"),
            "a key is process-stable: string.GetHashCode is randomized and would move anchors between exports");
    }

    [TestMethod]
    public void Write_ChartIsWellFormedXmlAndBreaksAcrossSilence()
    {
        var html = Render(Sample());
        var charts = SvgElements(html).ToList();

        Assert.AreEqual(1, charts.Count, "one chart for the one lane that has data");
        var svg = XDocument.Parse(charts[0]);
        var paths = svg.Descendants().Where(node => node.Name.LocalName == "path").ToList();
        Assert.AreEqual(1, paths.Count);
        var stroke = paths[0].Attribute("stroke")?.Value;
        Assert.AreEqual("var(--chart-1)", stroke);
        StringAssert.Contains(html, $"style=\"background:{stroke}\"");

        // Two clusters three minutes apart: two subpaths, not one diagonal invented across the quiet.
        var d = paths[0].Attribute("d")!.Value;
        Assert.AreEqual(2, d.Count(c => c == 'M'), $"a silence inside a series must lift the pen: {d}");

        // Coordinates are invariant: a comma decimal separator would be a broken path, not a French chart.
        Assert.IsFalse(d.Contains(',', StringComparison.Ordinal), $"coordinate list carries a group separator: {d}");
    }

    [TestMethod]
    public void Write_RankedChartsHaveFifteenCheckboxesWithOnlyTheFirstThreeChecked()
    {
        var lines = Enumerable.Range(1, 15).Select(rank => new RaidReportSeries
        {
            Name = $"Raider {rank}", TotalAmount = 1000 - rank,
            Points = [new RaidReportPoint(100, 500, 83), new RaidReportPoint(106, 480, 80)]
        }).ToArray();
        var tankLines = lines.Select((line, i) => i == 0 ? line : new RaidReportSeries
        {
            Name = $"Defender {i + 1}", TotalAmount = line.TotalAmount, Points = line.Points
        }).ToArray();
        var html = Render(Sample(chartSeries: lines, tankChartSeries: tankLines));
        var charts = SvgElements(html).Select(XDocument.Parse).ToList();
        Assert.AreEqual(2, charts.Count);
        var svg = charts[0];
        var paths = svg.Descendants().Where(node => node.Name.LocalName == "path").ToList();
        var toggles = Regex.Matches(Pane(html, "damage-charts"), "<input[^>]+class=\"series-toggle\"[^>]+>")
            .Select(match => XElement.Parse(match.Value[..^1] + "/>")).ToArray();
        Assert.HasCount(15, paths);
        Assert.HasCount(15, toggles);
        foreach (var chart in charts)
        {
            Assert.AreEqual(15, chart.Descendants().Where(node => node.Name.LocalName == "path")
                .Attributes("stroke").Select(attribute => attribute.Value).Distinct().Count(),
                "the shared name cannot collide with a new name in the second chart");
        }
        for (var i = 0; i < paths.Count; i++)
        {
            var visible = i < 3;
            Assert.AreEqual(paths[i].Attribute("data-series")?.Value, toggles[i].Attribute("data-series")?.Value);
            Assert.AreEqual("checkbox", toggles[i].Attribute("type")?.Value);
            Assert.AreEqual(visible, toggles[i].Attribute("checked") is not null);
            Assert.AreEqual(visible, paths[i].Attribute("visibility")?.Value != "hidden");
            Assert.AreEqual(2, Regex.Matches(html, $"--chart-{i + 1}:").Count, "each colour exists in both palettes");
        }
    }

    [TestMethod]
    public void Write_ChartFitsTheInitiallyCheckedLinesAndKeepsEachSeriesScale()
    {
        const long hiddenPeak = 1_000_000_000_000_000L;
        var lines = new[] { 300L, 600L, 1200L, hiddenPeak }.Select(peak => new RaidReportSeries
        {
            Name = "Raider " + peak, TotalAmount = peak * 6,
            Points = [new RaidReportPoint(100, peak * 6, peak), new RaidReportPoint(106, peak * 3, peak / 2)]
        }).ToArray();
        var svg = XDocument.Parse(SvgElements(Render(Sample(chartSeries: lines))).Single());
        var axis = svg.Descendants().Single(node => node.Attribute("class")?.Value == "rate-axis");
        Assert.AreEqual(StatsUtil.FormatTotals(1200), axis.Elements().Last().Value, "a hidden spike must not set the opening maximum");
        var paths = svg.Descendants().Where(node => node.Name.LocalName == "path").ToArray();
        Assert.AreEqual("scale(1 0.25)", paths[0].Attribute("transform")?.Value);
        Assert.AreEqual("scale(1 0.5)", paths[1].Attribute("transform")?.Value);
        Assert.AreEqual(paths[0].Attribute("d")?.Value, paths[3].Attribute("d")?.Value,
            "both paths retain their shape at their own peak, even when one is much larger");
        Assert.AreEqual("1000000000000000", paths[3].Attribute("data-peak")?.Value);
        Assert.AreEqual(StatsUtil.FormatTotals(hiddenPeak), paths[3].Attribute("data-tick-4")?.Value,
            "the browser can switch to the new maximum without recalculating points or rounding the tick to another locale");
    }

    [TestMethod]
    public void Write_ReducedChartBreaksEvenWhenTheFirstPointOfARunWasDropped()
    {
        // The 100-second buckets thin this continuous run without inserting breaks between its kept samples.
        var points = Enumerable.Range(100, 602).Select(second => new RaidReportPoint(second, 60, 10)).ToList();
        points.AddRange([
            new RaidReportPoint(720, 120, 20, startsRun: true), new RaidReportPoint(740, 600, 100),
            new RaidReportPoint(745, 180, 30), new RaidReportPoint(790, 480, 80), new RaidReportPoint(798, 180, 30),
            new RaidReportPoint(15100, 300, 50)
        ]);

        var svg = XDocument.Parse(SvgElements(Render(Sample(chartPoints: points))).Single());
        var path = svg.Descendants().Single(node => node.Name.LocalName == "path");
        var commands = path.Attribute("d")!.Value;
        // 720 starts a window and 790 follows silence. Neither is an extreme or edge, so their next kept points must lift the pen.
        Assert.AreEqual(4, commands.Count(c => c == 'M'));
        Assert.AreEqual(3, CountOccurrences(commands, "h0"), "a pull with one kept point must still draw a dot");
        Assert.AreEqual("round", path.Attribute("stroke-linecap")?.Value);
    }

    [TestMethod]
    public void Write_ReducedChartIncludesTheEndpointWithoutExceedingThePointBudget()
    {
        // Each bucket has a distinct first, last, high and low; the last bucket also includes the exact axis endpoint.
        var points = Enumerable.Range(100, 601)
            .Select(second => new RaidReportPoint(second, 60, (second % 4) switch { 1 => 5, 2 => 15, _ => 10 })).ToList();
        var svg = XDocument.Parse(SvgElements(Render(Sample(chartPoints: points))).Single());
        var commands = svg.Descendants().Single(node => node.Name.LocalName == "path").Attribute("d")!.Value;
        Assert.AreEqual(600, commands.Count(c => c is 'M' or 'L'));
        StringAssert.Contains(commands, "L628 ", "the exact axis endpoint must survive thinning");
    }

    [TestMethod]
    public void Write_ClockLabelsLeaveRoomForTheFullEndpoints()
    {
        var svg = SvgElements(Render(Sample())).Single();

        // A clock label carries a colon between the hours and minutes; the rate scale never does.
        var ticks = Regex.Matches(svg,
                "<text class=\"axis\" x=\"(?<x>[\\d.]+)\" y=\"[\\d.]+\" text-anchor=\"(?<anchor>[a-z]+)\">(?<label>[^<]*)</text>")
            .Where(match => match.Groups["label"].Value.Contains(':', StringComparison.Ordinal))
            .ToList();

        Assert.AreEqual(4, ticks.Count, "more full timestamps would overlap the inward-facing endpoints");
        Assert.AreEqual("start", ticks[0].Groups["anchor"].Value, "the opening label must grow rightward");
        Assert.AreEqual("end", ticks[^1].Groups["anchor"].Value, "the closing label must grow leftward");
        foreach (var middle in ticks.Skip(1).SkipLast(1))
        {
            Assert.AreEqual("middle", middle.Groups["anchor"].Value);
        }
    }

    [TestMethod]
    public void Write_CellsCarryTheirExactValueForSorting()
    {
        var html = Render(Sample());

        /*
         * 1.23 trillion exceeds what a JavaScript Number holds exactly, which is why the sort key is the digits
         * themselves and the script compares BigInt. The display cell may be rounded; the key may not.
         */
        Assert.IsTrue(html.Contains("data-sort=\"1234567890123\"", StringComparison.Ordinal),
            "a damage total wider than a double still sorts on its exact value");

        // A spell matrix leaves a non-cell blank rather than printing a zero that reads like a measurement of nothing.
        Assert.IsTrue(html.Contains("class=\"num blank\" data-sort=\"0\"", StringComparison.Ordinal));
    }

    [TestMethod]
    public void Write_SpellCountsShowInterruptionsInThePlayerCastCellOnly()
    {
        var group = new RaidSpellClassGroup
        {
            ClassName = "Wizard",
            Players = [new RaidSpellColumn(HostileName, "Wizard")],
            Casts =
            [
                new RaidSpellRow
                {
                    Spell = "Completed", Total = 3, Interrupted = 1, ByPlayer = new Dictionary<string, uint> { [HostileName] = 3 },
                    InterruptedByPlayer = new Dictionary<string, uint> { [HostileName] = 1 }
                },
                new RaidSpellRow
                {
                    Spell = "Interrupted only", Interrupted = 2, ByPlayer = new Dictionary<string, uint>(),
                    InterruptedByPlayer = new Dictionary<string, uint> { [HostileName] = 2 }
                }
            ],
            Received = [new RaidSpellRow { Spell = "Completed", Total = 4, ByPlayer = new Dictionary<string, uint> { [HostileName] = 4 } }],
            CastTotal = 3, ReceivedTotal = 4, InterruptedTotal = 3
        };
        var spells = Pane(Render(Sample(spellClasses: [group])), "spells");
        var matrices = Regex.Matches(spells, "<table class=\"matrix sortable\">.*?</table>", RegexOptions.Singleline)
            .Select(match => XElement.Parse(match.Value)).ToArray();
        Assert.HasCount(2, matrices);
        Assert.HasCount(3, matrices[0].Descendants("thead").Descendants("th"), "only Spell, Total and the player column");
        var casts = matrices[0].Descendants("tbody").Elements("tr").Select(row => row.Elements("td").ToArray()).ToArray();
        CollectionAssert.AreEqual(new[] { "3", "3 (1)" }, casts[0].Select(cell => cell.Value).ToArray());
        CollectionAssert.AreEqual(new[] { "0", "0 (2)" }, casts[1].Select(cell => cell.Value).ToArray());
        Assert.AreEqual("3", casts[0][1].Attribute("data-sort")?.Value, "sort by completed casts, not interruptions");
        Assert.AreEqual("4", matrices[1].Descendants("tbody").Descendants("td").Last().Value, "received counts have no suffix");
    }

    [TestMethod]
    public void Write_EachLargeSpellMatrixKeepsItsOwnSearchControls()
    {
        var many = Enumerable.Range(0, 32).Select(i => new RaidSpellRow
        {
            Spell = "Spell " + i, Total = (uint)(32 - i), Interrupted = 0,
            ByPlayer = new Dictionary<string, uint> { [QuotedName] = (uint)(32 - i) }
        }).ToList();
        var groups = new List<RaidSpellClassGroup>
        {
            new()
            {
                ClassName = "Druid", Players = [new RaidSpellColumn(QuotedName, "Druid")],
                Casts = many, Received = many.Take(30).ToList(),
                CastTotal = many.Sum(row => row.Total), ReceivedTotal = 465, InterruptedTotal = 0
            },
            new()
            {
                ClassName = "Shaman", Players = [new RaidSpellColumn(HostileName, "Shaman")],
                Casts = [new RaidSpellRow { Spell = "Call of Fire", Total = 2, ByPlayer = new Dictionary<string, uint> { [HostileName] = 2 } }],
                Received = [new RaidSpellRow { Spell = "Call of Fire", Total = 1, ByPlayer = new Dictionary<string, uint> { [HostileName] = 1 } }],
                CastTotal = 2, ReceivedTotal = 1, InterruptedTotal = 0
            }
        };

        var html = Render(Sample(spellClasses: groups));
        var spells = Pane(html, "spells");

        var tables = System.Text.RegularExpressions.Regex.Matches(spells,
            "<div class=\"matrix\">\\s*<h4>(Casts|Received) \\(\\d+\\)</h4>\\s*"
            + "(<div class=\"matrix-search\" hidden>[^\\n]+</div>\\s*)?"
            + "<div class=\"scroll\">\\s*<table class=\"matrix sortable\">");
        StringAssert.Contains(spells, "465 received</summary>");
        CollectionAssert.AreEqual(new[] { "Casts", "Received", "Casts", "Received" },
            tables.Select(match => match.Groups[1].Value).ToList());
        CollectionAssert.AreEqual(new[] { true, true, false, false },
            tables.Select(match => match.Groups[2].Success).ToList(),
            "the search script looks for the table inside the controls' own matrix container");
    }

    [TestMethod]
    [DataRow("damage", "#|Name|Damage|% Total|Class|Sec|DPS|SDPS|Group|# Hits|Av Hit|Max Hit|Best Sec|% Crit|Specials", "Damage",
        "1|1234567890123|10000|60|20576131502|3429355250|0|42|29394473574|98765|43210|2381")]
    [DataRow("healing", "#|Name|HPS|Healing|Over Healed|% Over|Potential Heals|Sec|Class|% Total|SHPS|# Heals|Av Heal|Max Heal|% Crit|Specials",
        "Healing", "1|133|4000|1500|2727|5500|30|10000|11|8|500|1500|3750")]
    [DataRow("tanking", "#|Name|Damage|% Total|Class|Sec|DPS|SDPS|Healed|# Hits|Av Hit|Max Hit|Best Sec|Specials", "Damage",
        "1|900|10000|30|30|2|4000|9|100|300|400")]
    public void Write_SummaryUsesDesktopValuesAndSortsByTotal(string paneId, string expectedColumns,
        string sortedBy, string expectedSortKeys)
    {
        var pane = Pane(Render(Sample()), paneId);
        var head = System.Text.RegularExpressions.Regex.Match(pane, "<thead>[^\\n]+</thead>");
        var headers = XElement.Parse(head.Value).Descendants("th").ToList();
        var columns = headers.Select(cell => cell.Value).ToList();
        Assert.AreEqual(expectedColumns, string.Join('|', columns));
        Assert.AreEqual(sortedBy, headers.Single(header => header.Attribute("aria-sort")?.Value == "descending").Value);

        var optional = Regex.Matches(pane, "data-column=\"(\\d+)\">").Select(match => int.Parse(match.Groups[1].Value)).ToList();
        var pinned = columns.Where((_, index) => !optional.Contains(index)).ToArray();
        CollectionAssert.AreEqual(paneId == "healing" ? new[] { "#", "Name", "HPS", "Healing" } : new[] { "#", "Name", "Damage", "DPS" },
            pinned, "the narrow view must leave rank, name, rate and amount visible");

        var firstRow = System.Text.RegularExpressions.Regex.Match(pane, "<tr class=\"row\"[^\\n]+</tr>");
        var cells = XElement.Parse(firstRow.Value).Elements("td").ToList();
        Assert.AreEqual(columns.Count, cells.Count);
        Assert.AreEqual(expectedSortKeys, string.Join('|', cells.Attributes("data-sort").Select(key => key.Value)));
        if (paneId == "healing") Assert.AreEqual("27.27%", cells[columns.IndexOf("% Over")].Value);
        else Assert.AreEqual(columns.IndexOf("Damage"), cells.FindIndex(cell => cell.Element("span")?.Attribute("class")?.Value == "bar"));
    }

    /*
     * A summary row has nothing above it, so its share is of the lane's grand total. `PlayerStats.Percent` is the
     * parent-relative number the breakdown rows use and stays 100 on a top-level row that nobody re-parented, which put
     * "100%" beside every name - including one holding 10 damage next to one holding 1.2 trillion.
     */
    [TestMethod]
    public void Write_PercentColumnIsTheShareOfTheBoardTotal()
    {
        var html = Render(Sample());
        var damage = Pane(html, "damage");

        /*
         * Only the board's own share cells. A breakdown row's percent is parent-relative and legitimately reads 100% for the one
         * source inside a group, so this asserts on the column that carried the wrong denominator - not on every percent nearby.
         */
        var head = XElement.Parse(Regex.Match(damage, "<thead>[^\\n]+</thead>").Value);
        var shareIndex = head.Descendants("th").ToList().FindIndex(cell => cell.Value == "% Total");
        var shares = Regex.Matches(damage, "<tr class=\"row\"[^\\n]+</tr>")
            .Select(match => XElement.Parse(match.Value).Elements("td").ElementAt(shareIndex).Value).ToList();

        CollectionAssert.AreEqual(new[] { "100%", "0%" }, shares,
            "each row's share of the lane total, and no second name claiming the whole");
    }

    /*
     * The whole shell rests on one property: a breakdown appears exactly once, under the row that explains it. A repeated id would
     * make an anchor resolve to whichever copy the browser found first, and a repeated table is a second answer to keep in step.
     */
    [TestMethod]
    public void Write_EveryAnchorIsUniqueAndHostedInThePaneThatOwnsIt()
    {
        var html = Render(Sample());

        var ids = System.Text.RegularExpressions.Regex.Matches(html, "id=\"([^\"]+)\"")
            .Select(match => match.Groups[1].Value).ToList();
        CollectionAssert.AreEqual(ids.Distinct(StringComparer.Ordinal).ToList(), ids, "two elements share an id, so an anchor cannot resolve");

        var hostile = RaidReportId.PlayerKey(HostileName);
        var quoted = RaidReportId.PlayerKey(QuotedName);

        StringAssert.Contains(Pane(html, "damage"), "id=\"" + hostile + "-damage\"", "what a name dealt belongs under its damage row");
        StringAssert.Contains(Pane(html, "healing"), "id=\"" + quoted + "-healing\"", "what a healer healed belongs under its healing row");

        Assert.IsFalse(Pane(html, "healing").Contains("id=\"" + hostile + "-damage\"", StringComparison.Ordinal),
            "the same breakdown printed in two panes");

        // A direct band link looks up its owner past any intervening contributors.
        var bands = Regex.Matches(html, "<tr class=\"detail\" id=\"");
        var owned = Regex.Matches(html,
            "<tr class=\"row\"[^>]*data-band=\"(?<id>[^\"]+)\"[^>]*>[^\n]*</tr>\\s*"
            + "(?:<tr class=\"contributor\"[^\n]*</tr>\\s*)*<tr class=\"detail\" id=\"\\k<id>\"");
        Assert.IsTrue(bands.Count > 0, "the fixture writes no drill-in band to resolve");
        Assert.AreEqual(bands.Count, owned.Count, "a band is separated from the row that carries its id");
    }

    /*
     * A participant with no row in a lane has nowhere else for those numbers to live. Here the wizard dealt damage (so it has a
     * Damage row) but never tanked, so its received-healing table has to sit under its Players row rather than disappear along with
     * the Tanking row it never had. The Players pane hosts exactly that remainder - nothing a board already shows.
     */
    [TestMethod]
    public void Write_AParticipantWithNoRowInALaneKeepsThoseNumbersInThePlayersPane()
    {
        var html = Render(Sample());
        var hostile = RaidReportId.PlayerKey(HostileName);
        var received = hostile + "-received";

        var players = Pane(html, "players");
        var band = hostile + "-left-band";
        StringAssert.Contains(players, "id=\"" + received + "\"", "a breakdown with no board row to host it would be lost");
        StringAssert.Contains(players, "href=\"#" + received + "\"");
        StringAssert.Contains(players, "data-band=\"" + band + "\"");
        StringAssert.Contains(players, "aria-controls=\"" + band + "\"");
        StringAssert.Contains(players, "<tr class=\"detail\" id=\"" + band + "\"");
        Assert.IsFalse(Pane(html, "tanking").Contains(received, StringComparison.Ordinal), "the tanking pane has no row of theirs to expand");
        Assert.IsFalse(players.Contains("id=\"" + hostile + "-damage\"", StringComparison.Ordinal),
            "the Players pane repeated a breakdown a board row already hosts");
    }

    [TestMethod]
    public void Write_FoldedRowHasSeparateContributorAndDetailsActions()
    {
        var damage = Pane(Render(Sample(folded: true)), "damage");
        var band = RaidReportId.PlayerKey(HostileName) + "-damage-band";
        var parent = XElement.Parse(Regex.Match(damage, "<tr class=\"row\"[^\\n]*</tr>").Value);
        var buttons = parent.Descendants("button").ToList();
        Assert.AreEqual(band, buttons.Single(button => button.Value == "Details").Attribute("aria-controls")?.Value);
        var ids = (string?)buttons.Single(button => button.Attribute("class")?.Value == "contributors-toggle").Attribute("aria-controls");
        var children = Regex.Matches(damage, "<tr class=\"contributor\"[^\\n]*</tr>").Select(match => XElement.Parse(match.Value)).ToList();
        Assert.AreEqual(2, children.Count);
        Assert.AreEqual(ids, string.Join(' ', children.Attributes("id").Select(id => id.Value)));
        Assert.AreEqual("#" + band + "-part-0", children[0].Descendants("a").Single().Attribute("href")?.Value);
        StringAssert.Contains(damage, "id=\"" + band + "-part-0\"><td");
        Assert.IsFalse(children[1].Descendants("a").Any(), "an empty contributor breakdown offers no dead link");
    }

    [TestMethod]
    public void Write_GroupSwitchBelongsToDpsAndKeepsBothAnchors()
    {
        Assert.DoesNotContain("href=\"#groups\"", Render(Sample()), "no group assignments, no Groups link");
        var html = Render(Sample(groupView: true));
        Assert.DoesNotContain("href=\"#groups\"", Rail(html));
        StringAssert.Contains(html, "id=\"groups\" data-rail=\"damage\"");
        foreach (var (pane, active) in new[] { ("damage", "Players"), ("groups", "Groups"), ("damage-charts", "Charts") })
        {
            var toolbar = Regex.Match(Pane(html, pane), "<div class=\"board-toolbar\">(<nav class=\"board-views\".*?</nav>)");
            var links = XElement.Parse(toolbar.Groups[1].Value).Elements("a").ToArray();
            CollectionAssert.AreEqual(new[] { "#damage", "#groups", "#damage-charts" }, links.Attributes("href").Select(attr => attr.Value).ToArray());
            Assert.AreEqual(active, links.Single(link => link.Attribute("aria-current") is not null).Value);
        }
    }

    [TestMethod]
    public void Write_GroupMembersLinkToTheDpsBoardInsteadOfRepeatingTheirBreakdowns()
    {
        var html = Render(Sample(folded: true, groupView: true));
        var view = Pane(html, "groups");
        StringAssert.Contains(view, ">DPS Group View</h2>");
        var id = RaidReportId.PlayerKey(HostileName) + "-damage-band";
        StringAssert.Contains(view, "href=\"#" + id + "\"");
        Assert.DoesNotContain("id=\"" + id + "\"", view);
        StringAssert.Contains(Pane(html, "damage"), "id=\"" + id + "\"");
        StringAssert.Contains(view, "aria-controls=\"member-1-0\"");
        StringAssert.Contains(view, "<tr class=\"contributor\" id=\"member-1-0\">");
    }

    [TestMethod]
    public void Write_FightListUsesRoundedNpcDamageWithAnExactSortKey()
    {
        var fights = Pane(Render(Sample()), "fights");
        StringAssert.Contains(fights, ">HP</th>");
        StringAssert.Contains(fights, "data-sort=\"23456\">23K</td>");
        Assert.DoesNotContain("About fight times", fights);
    }

    [TestMethod]
    public void Write_SpecialsLinksToTheExactDeathBand()
    {
        var html = Render(Sample());
        var cells = Regex.Matches(Pane(html, "damage"), "<td class=\"specials\">.*?</td>")
            .Select(match => XElement.Parse(match.Value)).ToArray();
        Assert.AreEqual("DX", cells[0].Value, "the link is the code itself, not an extra control");
        var link = cells[0].Elements("a").Single();
        Assert.AreEqual("X", link.Value);
        Assert.AreEqual("#death-1", link.Attribute("href")?.Value);
        Assert.AreEqual($"X: Death 1 for {HostileName}", link.Attribute("aria-label")?.Value);
        Assert.AreEqual(string.Empty, cells[1].Value, "a row with no deaths offers no link");
        var log = Pane(html, "deaths");
        StringAssert.Contains(log, "<tr class=\"detail\" id=\"death-1\">");
        StringAssert.Contains(log, "&lt;img src=x onerror=alert(1)&gt; has been slain!");
        StringAssert.Contains(log, "Hurricane of &#x27;Blades&#x27; &amp; Sleet");
    }

    [TestMethod]
    public void Write_EachXLinksToThatPlayersCorrespondingDeathWhenPresent()
    {
        var deaths = new RaidReportDeath[]
        {
            new(100, HostileName, null, null, []),
            new(101, QuotedName, null, null, []),
            new(102, HostileName, null, null, [])
        };
        var damage = Pane(Render(Sample(deaths: deaths, specials: "DXGXMX")), "damage");
        var cell = XElement.Parse(Regex.Match(damage, "<td class=\"specials\">.*?</td>").Value);
        Assert.AreEqual("DXGXMX", cell.Value);
        CollectionAssert.AreEqual(new[] { "#death-1", "#death-3" },
            cell.Elements("a").Attributes("href").Select(href => href.Value).ToArray(),
            "skip other players' deaths and leave an unmatched X as text");
    }

    [TestMethod]
    public void Write_DeathActivityKeepsSameSecondEventsTogetherAndEndsWithTheDeath()
    {
        var deaths = new RaidReportDeath[]
        {
            new(100, HostileName, QuotedName, $"{HostileName} was slain.",
            [
                new(99, RaidDeathEventType.Damage, QuotedName, "Slashes", 99),
                new(100, RaidDeathEventType.Healing, "First healer", null, 180),
                new(100, RaidDeathEventType.Healing, "Second healer", null, 220),
                new(100, RaidDeathEventType.Spell, null, AmpersandSpell, null),
                new(100, RaidDeathEventType.Spell, null, "Second spell", null)
            ]),
            new(101, QuotedName, null, null, [])
        };
        var pane = Pane(Render(Sample(deaths: deaths)), "deaths");
        var details = Regex.Matches(pane, "<table class=\"compact death-activity\">.*?</table>", RegexOptions.Singleline)
            .Select(match => XElement.Parse(match.Value)).ToArray();
        Assert.HasCount(2, details);
        var rows = details[0].Descendants("tbody").Elements("tr").ToArray();
        Assert.HasCount(3, rows, "one row per activity second, then a standalone death line");
        var sameSecond = rows[1].Elements("td").ToArray();
        Assert.AreEqual("00:01:40", sameSecond[0].Value);
        CollectionAssert.AreEqual(new[] { "First healer 180", "Second healer 220" },
            sameSecond[2].Elements("div").Select(item => item.Value).ToArray());
        CollectionAssert.AreEqual(new[] { AmpersandSpell, "Second spell" },
            sameSecond[3].Elements("div").Select(item => item.Value).ToArray());
        Assert.AreEqual("death-result", rows[^1].Attribute("class")?.Value);
        CollectionAssert.AreEqual(new[] { "00:01:40", $"{HostileName} was slain." },
            rows[^1].Elements("td").Select(cell => cell.Value).ToArray());
        Assert.AreEqual($"{QuotedName} died.", details[1].Descendants("tbody").Elements("tr").Single().Elements("td").Last().Value,
            "even without any activity or source sentence, the death is shown");
    }

    [TestMethod]
    [DataRow("damage", HostileName)]
    [DataRow("healing", QuotedName)]
    public void Write_SummaryNamesWithoutChildrenArePlainText(string lane, string name)
    {
        var pane = Pane(Render(Sample()), lane);
        var row = XElement.Parse(Regex.Match(pane, "<tr class=\"row\"[^\\n]*</tr>").Value);
        var nameCell = row.Elements("td").Single(cell => cell.Attribute("class")?.Value == "name");
        var actions = nameCell.Element("div");
        Assert.AreEqual(name, actions?.Element("span")?.Value);
        var details = nameCell.Descendants("button").Single();
        Assert.AreEqual("Details", details.Value);
        Assert.AreEqual(RaidReportId.PlayerKey(name) + $"-{lane}-band", details.Attribute("aria-controls")?.Value);
        Assert.IsFalse(nameCell.Descendants("span").Any(span => span.Attribute("class")?.Value == "expander-icon"));
    }

    [TestMethod]
    public void Write_RowWithoutDetailsOrContributorsHasNoAction()
    {
        var pane = Pane(Render(Sample()), "damage");
        var row = XElement.Parse(Regex.Matches(pane, "<tr class=\"row\"[^\\n]*</tr>")[1].Value);
        var nameCell = row.Elements("td").Single(cell => cell.Attribute("class")?.Value == "name");
        Assert.AreEqual("A stone sentinel", nameCell.Value);
        Assert.IsFalse(nameCell.HasElements);
    }

    [TestMethod]
    public void Write_ChartsHaveTheirOwnViewInsteadOfExpandingTheTable()
    {
        var html = Render(Sample());
        var damage = Pane(html, "damage");
        var charts = Pane(html, "damage-charts");
        StringAssert.Contains(damage, "href=\"#damage-charts\">Charts</a>");
        Assert.DoesNotContain("<figure class=\"chart\">", damage);
        StringAssert.Contains(charts, "id=\"damage-charts\" data-rail=\"damage\"");
        StringAssert.Contains(charts, "href=\"#damage\">Players</a>");
        StringAssert.Contains(charts, "<figure class=\"chart\">");
        Assert.DoesNotContain("class=\"board-views\"", Pane(html, "healing"), "a board with no chart has no switch");

        /*
         * A column definition is a tooltip on the header cell, not a control inside it: an inline disclosure in a <th> costs the
         * header a second line box, which drops the sort arrow under the word and lets any number of popups stack on each other.
         */
        StringAssert.Contains(damage, "title=\"SDPS: damage divided by the raid&#x27;s time.\"");
        Assert.IsFalse(damage.Contains("column-help", StringComparison.Ordinal),
            "a header help control would make the sortable header cell two lines tall");

        // An action says what it opens, in words a reader can see - not only in an attribute a mouse user never looks at.
        StringAssert.Contains(Pane(html, "players"), ">Breakdown<span class=\"to-band\" aria-hidden=\"true\"></span></a>");
        StringAssert.Contains(Pane(html, "players"), "aria-label=\"Breakdown in Healing\"");
    }

    /*
     * The report's pictures are a closed set, and none of them carries meaning alone: every mark is aria-hidden with the desktop
     * word beside it, so assistive tech, a browser that cannot draw the shape and a printed page all read the same thing. This also
     * catches a <use> pointing at a symbol the sprite never declared, which draws nothing at all.
     */
    [TestMethod]
    public void Write_IconsDecorateAndNeverCarryMeaning()
    {
        var html = Render(Sample());

        var declared = Regex.Matches(html, "<symbol id=\"([^\"]+)\"")
            .Select(match => match.Groups[1].Value).ToList();
        CollectionAssert.AreEquivalent(new[] { "i-damage", "i-healing", "i-taken", "i-calculator" }, declared,
            "the icon set is closed");
        StringAssert.Contains(Rail(html), "<use href=\"#i-calculator\"/></svg>Spell Counts");

        foreach (Match reference in Regex.Matches(html, "<use href=\"#([^\"]+)\""))
        {
            Assert.IsTrue(declared.Contains(reference.Groups[1].Value, StringComparer.Ordinal),
                $"a mark references {reference.Groups[1].Value}, which the sprite does not declare");
        }

        foreach (Match mark in Regex.Matches(html, "<svg class=\"icon\"[^>]*>"))
        {
            StringAssert.Contains(mark.Value, "aria-hidden=\"true\"", "a picture may not speak for itself");
        }

        /*
         * Every breakdown heading wears its mark and its word together. The only headings without one are a spell matrix's own
         * captions, which count casts rather than describe a kind of number.
         */
        foreach (Match heading in Regex.Matches(html, "<h4>(?<body>[^<]*)"))
        {
            var word = heading.Groups["body"].Value;
            Assert.IsTrue(word.Length == 0 || word.StartsWith("Casts", StringComparison.Ordinal)
              || word.StartsWith("Received", StringComparison.Ordinal),
                $"a breakdown heading printed its word without its mark: {word}");
        }

        StringAssert.Contains(html, "<use href=\"#i-healing\"/></svg>Healing done by spell");

        // A disclosure's word is the only thing print and assistive tech get, so no summary may be just a dingbat.
        foreach (Match summary in Regex.Matches(html, "<summary[^>]*>([^<]*)</summary>"))
        {
            Assert.IsTrue(summary.Groups[1].Value.All(c => c < 0x2500 || c > 0x27BF),
                $"a disclosure summary carries a dingbat: {summary.Groups[1].Value}");
        }
    }

    [TestMethod]
    public void Write_SpellMatrixActorHeadersOnlySort()
    {
        var spells = Pane(Render(Sample()), "spells");
        StringAssert.Contains(spells, "class=\"num actor sort\"><span class=\"actor-name\">Bob &quot;The&quot; Smith</span></th>");
        Assert.DoesNotContain("class=\"group-action\"", spells, "Spell Counts is not a route to a player's breakdown");
        StringAssert.Contains(spells, "id=\"spell-" + RaidReportId.SectionKey("Wizard") + "\"");
    }

    [TestMethod]
    public void Write_NoClassColumnOrFilterWhenThisBoardHasNoClasses()
    {
        var html = Render(new RaidReportData
        {
            Title = "One of everything",
            FightCount = 1,
            Fights = [new RaidReportFight("a door", 1, 1, 5)],
            FromTime = 1,
            ToTime = 5,
            CombatSeconds = 4,
            FilterGroups = [],
            Damage = new RaidSummarySection
            {
                Lane = RaidReportLane.Damage, Title = "Damage", GrandTotal = 7,
                Rows = [new RaidReportRow { Rank = 1, Name = "Solo", Total = 7, Seconds = 2, Rate = 3, RaidRate = 1, PercentOfRaid = 100f }]
            },
            Healing = new RaidSummarySection { Lane = RaidReportLane.Healing, Title = "Healing", Rows = [] },
            Tanking = new RaidSummarySection { Lane = RaidReportLane.Tanking, Title = "Tanking", Rows = [] },
            SpellClasses = [],
            Players = []
        });

        var damage = Pane(html, "damage");
        Assert.DoesNotContain(">Class<", damage);
        Assert.DoesNotContain("data-filter=\"class\"", damage);
    }

    /*
     * A zero is an answer, not a door: it stays a plain number. An action attached to an empty result teaches a reader that the
     * actions in this file cannot be trusted - which is worse than having no action at all.
     */
    [TestMethod]
    public void Write_AnEmptyAnswerOffersNoAction()
    {
        var players = Pane(Render(Sample()), "players");
        var zeros = 0;

        foreach (Match cell in Regex.Matches(players, "<td class=\"num\" data-sort=\"(?<sort>[^\"]*)\">(?<body>.*?)</td>"))
        {
            if (cell.Groups["sort"].Value != "0") continue;
            zeros++;
            Assert.IsFalse(cell.Groups["body"].Value.Contains("group-action", StringComparison.Ordinal),
                "a zero cell offered to open something");
        }

        Assert.IsTrue(zeros > 0, "the fixture has no zero cell to check");
    }

    /*
     * The report's marks are CSS content and inline symbols, never a colour emoji: U+2764 and friends ignore every colour in
     * the stylesheet, differ per platform, and turn a data page into a sticker sheet. Geometric shapes and arrows stay monochrome.
     */
    [TestMethod]
    public void Write_NothingDrawsAnEmoji()
    {
        foreach (var text in new[] { RaidReportStyle.Css, Render(Sample()) })
        {
            foreach (var c in text)
            {
                var emoji = c is >= '\u2600' and <= '\u27BF' or >= '\u2B00' and <= '\u2BFF' or >= '\uD83C' and <= '\uDBFF'
                  or '\uFE0F' or '\u200D';
                Assert.IsFalse(emoji, $"an emoji-presentation code point reached the file: U+{(int)c:X4}");
            }
        }
    }

    [TestMethod]
    public void Write_BreakdownHeadersDoNotOfferASortThatWouldFlattenTheTree()
    {
        var tables = System.Text.RegularExpressions.Regex.Matches(Render(Sample()),
            "<table class=\"compact[^\"]*\">\\s*<thead>[\\s\\S]*?</thead>");
        Assert.IsTrue(tables.Count > 0);
        for (var i = 0; i < tables.Count; i++)
        {
            Assert.DoesNotContain("sort", tables[i].Value, "breakdown order keeps contributors, groups and spells together");
        }
    }

    [TestMethod]
    public void Write_EmptyLanesSaySoInsteadOfVanishing()
    {
        var html = Render(new RaidReportData
        {
            Title = "A quiet night",
            FightCount = 1,
            Fights = [new RaidReportFight("a nameless door", 1, 10, 11)],
            FromTime = 10,
            ToTime = 11,
            CombatSeconds = 2,
            FilterGroups = [],
            Damage = new RaidSummarySection
            {
                Lane = RaidReportLane.Damage, Title = "Damage", Rows = [], Chart = null
            },
            Healing = new RaidSummarySection
            {
                Lane = RaidReportLane.Healing, Title = "Healing", Rows = [], Chart = null, Note = "Nothing healed inside this window."
            },
            Tanking = new RaidSummarySection
            {
                Lane = RaidReportLane.Tanking, Title = "Tanking", Rows = []
            },
            SpellClasses = [],
            Players = []
        });

        Assert.AreEqual(0, SvgElements(html).Count(), "a lane with no rows must not draw an empty box");
        StringAssert.Contains(html, "Nothing healed inside this window.");
        StringAssert.Contains(html, "No casts or spells received were recorded for the selected fights.");
        StringAssert.Contains(html, "No participant had numbers inside this selection.");
        Assert.DoesNotContain("href=\"#deaths\"", Rail(html));

        // Sections and headings still exist: an absent heading reads as a broken export, an empty one reads as an answer.
        foreach (var heading in new[] { ">DPS Summary<", ">Healing<", ">Tanking<", ">Spell Counts by Class<", ">Players<" })
        {
            StringAssert.Contains(html, heading);
        }
    }

    /*
     * A row may carry a page key that this report does not print — a name the pages refused while the board still counted it.
     * Printing the link anyway would put a dead anchor in a file someone else clicks on, so the writer asks first and falls
     * back to the plain name. (The production builder keeps rows and pages in step; this is the renderer refusing to be the
     * place where that guarantee breaks.)
     */
    [TestMethod]
    public void Write_ARowWhosePageIsAbsentLinksNowhere()
    {
        var orphanKey = RaidReportId.PlayerKey("Nobody Here");
        var html = Render(new RaidReportData
        {
            Title = "Orphan",
            FightCount = 1,
            Fights = [new RaidReportFight("a door", 1, 1, 5)],
            FromTime = 1,
            ToTime = 5,
            CombatSeconds = 4,
            FilterGroups = [],
            Damage = new RaidSummarySection
            {
                Lane = RaidReportLane.Damage, Title = "Damage", GrandTotal = 7,
                Rows = [new RaidReportRow { Rank = 1, Name = "Nobody Here", PlayerKey = orphanKey, Total = 7, Seconds = 2, Rate = 3, RaidRate = 1, PercentOfRaid = 100f }]
            },
            Healing = new RaidSummarySection
            {
                Lane = RaidReportLane.Healing, Title = "Healing", Rows = []
            },
            Tanking = new RaidSummarySection
            {
                Lane = RaidReportLane.Tanking, Title = "Tanking", Rows = []
            },
            SpellClasses = [],
            Players = []
        });

        Assert.IsFalse(html.Contains("#" + orphanKey, StringComparison.Ordinal), "a dead anchor reached the page");
        StringAssert.Contains(html, "Nobody Here");
    }

    /*
     * Twenty thousand fight lives is a real selection (a long night's "everything"), and the scope line at the top of the
     * report is a summary, not the appendix. It names a few encounters, says how many there were, and leaves the full list
     * to the collapsible table under it — which still carries every life.
     */
    [TestMethod]
    public void Write_AHugeSelectionSummarisesItsEncountersAndStillListsThemAll()
    {
        var fights = new List<RaidReportFight>();
        for (var i = 0; i < 300; i++) fights.Add(new RaidReportFight($"Encounter {i}", i, 100 + i * 20, 110 + i * 20));

        var html = Render(new RaidReportData
        {
            Title = "Long night",
            FightCount = fights.Count,
            Fights = fights,
            FromTime = 100,
            ToTime = 6200,
            CombatSeconds = 3000,
            FilterGroups = [],
            Damage = new RaidSummarySection { Lane = RaidReportLane.Damage, Title = "Damage", Rows = [] },
            Healing = new RaidSummarySection { Lane = RaidReportLane.Healing, Title = "Healing", Rows = [] },
            Tanking = new RaidSummarySection { Lane = RaidReportLane.Tanking, Title = "Tanking", Rows = [] },
            SpellClasses = [],
            Players = []
        });

        StringAssert.Contains(html, "300 different encounters");
        StringAssert.Contains(html, "<td>Encounter 299</td>", "the appendix must still list the last life");
        Assert.AreEqual(300, System.Text.RegularExpressions.Regex.Matches(html, "<td>Encounter \\d+</td>").Count);
    }

    /// <summary>The rail's own links, in primary and supporting groups.</summary>
    private static string Rail(string html)
    {
        var start = html.IndexOf("<nav class=\"rail\"", StringComparison.Ordinal);
        Assert.IsTrue(start >= 0, "the report has no rail");
        var end = html.IndexOf("</nav>", start, StringComparison.Ordinal);
        Assert.IsTrue(end > start, "the rail never closes");
        return html[start..end];
    }

    /// <summary>One pane's slice of the document, from its section id to the next pane's.</summary>
    private static string Pane(string html, string paneId)
    {
        var start = html.IndexOf("id=\"" + paneId + "\"", StringComparison.Ordinal);
        Assert.IsTrue(start >= 0, $"the report has no #{paneId} pane");
        var end = html.Length;
        foreach (var other in new[] { "damage", "healing", "tanking", "groups", "damage-charts", "healing-charts", "tanking-charts",
            "spells", "fights", "players", "deaths" })
        {
            var at = html.IndexOf("id=\"" + other + "\"", start + 1, StringComparison.Ordinal);
            if (at > 0 && at < end) end = at;
        }

        return html[start..end];
    }

    /// <summary>Chart SVGs only. The icon sprite at the top of the body is decoration markup, not a chart.</summary>
    private static IEnumerable<string> SvgElements(string html)
    {
        var cursor = 0;
        while (true)
        {
            var start = html.IndexOf("<svg", cursor, StringComparison.Ordinal);
            if (start < 0) yield break;
            var opening = html.Substring(start, Math.Min(30, html.Length - start));
            if (opening.StartsWith("<svg class=\"icon", StringComparison.Ordinal))
            {
                cursor = start + 4;
                continue;
            }

            var end = html.IndexOf("</svg>", start, StringComparison.Ordinal);
            Assert.IsTrue(end > 0, "an <svg> without a closing tag is not a report");
            yield return html[start..(end + "</svg>".Length)];
            cursor = end + "</svg>".Length;
        }
    }

    private static IEnumerable<string> UrlsOutsideNamespaces(string html)
    {
        // MatchCollection's public GetEnumerator is the non-generic one, so the element type is spelled here.
        foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(html, "https?://[^\\s\"'<]+"))
        {
            var value = match.Value;
            if (value.StartsWith("http://www.w3.org/2000/svg", StringComparison.Ordinal)) continue;
            yield return value;
        }
    }

    private static int CountOccurrences(string haystack, string needle)
    {
        var count = 0;
        for (var index = haystack.IndexOf(needle, StringComparison.Ordinal); index >= 0; index = haystack.IndexOf(needle, index + 1, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
