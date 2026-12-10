using System.IO;
using System.Text;
using System.Xml.Linq;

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

    private static RaidReportData Sample(bool withChart = true) => new()
    {
        Title = HostileTitle,
        FightCount = 2,
        Fights =
        [
            new RaidReportFight(HostileName, 1, 100, 160),
            new RaidReportFight(QuotedName, 2, 300, 360)
        ],
        FromTime = 100,
        ToTime = 360,
        CombatSeconds = 120,
        Filters = ["Melee included", "Pets folded"],
        Damage = new RaidSummarySection
        {
            Lane = RaidReportLane.Damage,
            Title = "Damage",
            TotalWord = "Damage",
            RateWord = "DPS",
            GrandTotal = 1234567890123L,
            Rows =
            [
                new RaidReportRow
                {
                    Rank = 1, Name = HostileName, ClassName = "Wizard", IsPlayer = true,
                    PlayerKey = RaidReportId.PlayerKey(HostileName), Total = 1234567890123L,
                    Seconds = 60, Rate = 20576131502, RaidRate = 3429355250, PercentOfRaid = 100f,
                    Hits = 42, Max = 98765
                },
                new RaidReportRow { Rank = 2, Name = "A stone sentinel", Total = 10, Seconds = 5, Rate = 2, RaidRate = 1, PercentOfRaid = 0f }
            ],
            Chart = withChart ? new RaidReportChart
            {
                Title = "Top ten damage dealt",
                UnitWord = "Damage dealt per second",
                FromTime = 100,
                ToTime = 360,
                WindowSeconds = 6,
                Series =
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
                        Points =
                        [
                            new RaidReportPoint(100, 500, 83), new RaidReportPoint(106, 480, 80),
                            new RaidReportPoint(300, 900, 150), new RaidReportPoint(306, 700, 116)
                        ]
                    }
                ]
            } : null
        },
        Healing = new RaidSummarySection
        {
            Lane = RaidReportLane.Healing,
            Title = "Healing",
            TotalWord = "Healing Done",
            RateWord = "HPS",
            GrandTotal = 4000,
            Rows =
            [
                new RaidReportRow
                {
                    Rank = 1, Name = QuotedName, ClassName = "Cleric", IsPlayer = true,
                    PlayerKey = RaidReportId.PlayerKey(QuotedName), Total = 4000, Seconds = 30,
                    Rate = 133, RaidRate = 11, PercentOfRaid = 100f, Hits = 8, Max = 1500
                }
            ],
            Chart = null,
            Note = "Healing is counted over the selection's window, not per fight id."
        },
        Tanking = new RaidSummarySection
        {
            Lane = RaidReportLane.Tanking,
            Title = "Tanking",
            TotalWord = "Damage Taken",
            RateWord = "DPS",
            GrandTotal = 900,
            Rows =
            [
                new RaidReportRow
                {
                    Rank = 1, Name = QuotedName, ClassName = "Cleric", IsPlayer = true,
                    PlayerKey = RaidReportId.PlayerKey(QuotedName), Total = 900, Seconds = 30,
                    Rate = 30, RaidRate = 2, PercentOfRaid = 100f, Hits = 9, Max = 300,
                    ReceivedHealing = 4000
                }
            ]
        },
        SpellClasses =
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

        // Two clusters three minutes apart: two subpaths, not one diagonal invented across the quiet.
        var d = paths[0].Attribute("d")!.Value;
        Assert.AreEqual(2, d.Count(c => c == 'M'), $"a silence inside a series must lift the pen: {d}");

        // Coordinates are invariant: a comma decimal separator would be a broken path, not a French chart.
        Assert.IsFalse(d.Contains(',', StringComparison.Ordinal), $"coordinate list carries a group separator: {d}");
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

    /*
     * A summary row has nothing above it, so its share is of the lane's grand total. `PlayerStats.Percent` is the
     * parent-relative number the breakdown rows use and stays 100 on a top-level row that nobody re-parented, which put
     * "100%" beside every name - including one holding 10 damage next to one holding 1.2 trillion.
     */
    [TestMethod]
    public void Write_PercentColumnIsTheShareOfTheBoardTotal()
    {
        var html = Render(Sample());
        var damage = html[html.IndexOf("id=\"damage\"", StringComparison.Ordinal)..html.IndexOf("id=\"healing\"", StringComparison.Ordinal)];

        Assert.AreEqual(1, CountOccurrences(damage, ">100%<"), "only the name holding the whole total may claim it");
        StringAssert.Contains(damage, ">0%<", "the 10-damage row prints its share of the board, not a parent-relative 100");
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
            Filters = [],
            Damage = new RaidSummarySection
            {
                Lane = RaidReportLane.Damage, Title = "Damage", TotalWord = "Damage", RateWord = "DPS",
                Rows = [], Chart = null
            },
            Healing = new RaidSummarySection
            {
                Lane = RaidReportLane.Healing, Title = "Healing", TotalWord = "Healing Done", RateWord = "HPS",
                Rows = [], Chart = null, Note = "Nothing healed inside this window."
            },
            Tanking = new RaidSummarySection
            {
                Lane = RaidReportLane.Tanking, Title = "Tanking", TotalWord = "Damage Taken", RateWord = "DPS",
                Rows = []
            },
            SpellClasses = [],
            Players = []
        });

        Assert.AreEqual(0, SvgElements(html).Count(), "a lane with no rows must not draw an empty box");
        StringAssert.Contains(html, "Nothing healed inside this window.");
        StringAssert.Contains(html, "No casts or landings fell inside these fights");
        StringAssert.Contains(html, "No participant had numbers inside this selection.");

        // Sections and headings still exist: an absent heading reads as a broken export, an empty one reads as an answer.
        foreach (var heading in new[] { ">Damage<", ">Healing<", ">Tanking<", ">Spell Counts by Class<", ">Players<" })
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
            Filters = [],
            Damage = new RaidSummarySection
            {
                Lane = RaidReportLane.Damage, Title = "Damage", TotalWord = "Damage", RateWord = "DPS", GrandTotal = 7,
                Rows = [new RaidReportRow { Rank = 1, Name = "Nobody Here", PlayerKey = orphanKey, Total = 7, Seconds = 2, Rate = 3, RaidRate = 1, PercentOfRaid = 100f }]
            },
            Healing = new RaidSummarySection
            {
                Lane = RaidReportLane.Healing, Title = "Healing", TotalWord = "Healing Done", RateWord = "HPS", Rows = []
            },
            Tanking = new RaidSummarySection
            {
                Lane = RaidReportLane.Tanking, Title = "Tanking", TotalWord = "Damage Taken", RateWord = "DPS", Rows = []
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
            Filters = [],
            Damage = new RaidSummarySection { Lane = RaidReportLane.Damage, Title = "Damage", TotalWord = "Damage", RateWord = "DPS", Rows = [] },
            Healing = new RaidSummarySection { Lane = RaidReportLane.Healing, Title = "Healing", TotalWord = "Healing Done", RateWord = "HPS", Rows = [] },
            Tanking = new RaidSummarySection { Lane = RaidReportLane.Tanking, Title = "Tanking", TotalWord = "Damage Taken", RateWord = "DPS", Rows = [] },
            SpellClasses = [],
            Players = []
        });

        StringAssert.Contains(html, "300 different encounters");
        StringAssert.Contains(html, "<td>Encounter 299</td>", "the appendix must still list the last life");
        Assert.AreEqual(300, System.Text.RegularExpressions.Regex.Matches(html, "<td>Encounter \\d+</td>").Count);
    }

    private static IEnumerable<string> SvgElements(string html)
    {
        var cursor = 0;
        while (true)
        {
            var start = html.IndexOf("<svg", cursor, StringComparison.Ordinal);
            if (start < 0) yield break;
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
