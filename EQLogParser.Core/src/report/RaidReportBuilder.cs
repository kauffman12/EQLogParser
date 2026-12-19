#nullable enable annotations

namespace EQLogParser;

internal sealed record RaidReportRequest(RaidReportScope Scope, string Title = "", int SessionId = 0, CancellationToken Stop = default);

// Reuse private board builds; only presentation and ranking live here.
// docs/DesignNotes.md → "The HTML raid report is one file, and its numbers are the boards' own".

internal static class RaidReportBuilder
{
  // Keep the ranked limit in step with the stylesheet's line colours.
  internal const int ChartSeriesLimit = 15;

  /// <summary>The lane's total on its own scale, so pull timing is visible without adding lines by eye.</summary>
  private static string AggregateWord(RaidReportLane lane) => lane switch
  {
    RaidReportLane.Healing => "Raid healing done",
    RaidReportLane.Tanking => "Raid damage taken",
    _ => "Raid damage dealt"
  };

  private const string SourceLabel = "HTML raid report";

  internal const string UnknownClassWord = "Unknown Class";
  internal const string MercenaryGroupWord = "Mercenaries";
  internal const string UnnamedRowWord = "(unnamed)";

  /*
   * The outcome words that are not a landed hit, mirroring LineChart's miss table. Only this report's own hit counters
   * read the flag — the plotted value is a bucket total, which a zero-amount outcome cannot move — but a counter that
   * quietly called "Dodge" a hit would be a worse report than a slower one.
   */
  private static readonly HashSet<string> NonHitTypes =
  [
    Labels.Absorb, Labels.DamageAbsorb, Labels.Block, Labels.Dodge, Labels.Parry, Labels.Riposte, Labels.Invulnerable, Labels.Miss
  ];

  /// <summary>Null only when the selection has nothing to ask about. An empty lane is a section that says so.</summary>
  internal static RaidReportData? Build(RaidReportRequest request)
  {
    request.Stop.ThrowIfCancellationRequested();
    var scope = request.Scope;
    var input = scope.Input;
    var fightRows = scope.Selected;
    if (fightRows.Count == 0) return null;

    var fromTime = fightRows.Min(fight => fight.BeginTime);
    var toTime = fightRows.Max(fight => fight.LastTime);
    var chartWindows = input.AllRanges.TimeSegments;

    var damageBuilder = new DamageStatsBuilder(
      collectDamageSeconds: scope.Options.DamageGroups.Values.Any(static group => group is >= 1 and <= 12));
    var damage = RunBoard(request, "damage", options =>
    {
      options.CollectHitTotals = false;   // a report has no hit-frequency histogram to keep raw amounts for
      var capture = new StatsGenerationEvent?[1];
      var groups = new List<List<ActionGroup>>[1];
      damageBuilder.EventsGenerationStatus += captured =>
      {
        if (captured.CombinedStats is null) return;
        capture[0] = captured;
        groups[0] = captured.Groups;
      };
      damageBuilder.BuildTotalStats(options);
      return (capture[0], groups[0] ?? []);
    });

    var tankingBuilder = new TankingStatsBuilder();
    var tanking = RunBoard(request, "tanking", options =>
    {
      options.DamageType = scope.Options.TankDamageType;
      options.CollectHitTotals = false;
      var capture = new StatsGenerationEvent?[1];
      var groups = new List<List<ActionGroup>>[1];
      tankingBuilder.EventsGenerationStatus += captured =>
      {
        if (captured.CombinedStats is null) return;
        capture[0] = captured;
        groups[0] = captured.Groups;
      };
      tankingBuilder.BuildTotalStats(options);
      return (capture[0], groups[0] ?? []);
    });

    /*
     * Healing is the lane with no fight foreign key: the same window object the damage boards got, over the heals this
     * selection's materialization carried. A non-null empty list means "this window healed nothing" and keeps its own
     * section — null would mean "say nothing about healing", which is how a report ends up quoting another selection.
     */
    var healingBuilder = new HealingStatsBuilder();
    var healing = RunBoard(request, "healing", options =>
    {
      options.Heals = input.Heals ?? [];
      var capture = new StatsGenerationEvent?[1];
      var groups = new List<List<ActionGroup>>[1];
      healingBuilder.EventsGenerationStatus += captured =>
      {
        if (captured.CombinedStats is null) return;
        capture[0] = captured;
        groups[0] = captured.Groups;
      };
      healingBuilder.BuildTotalStats(options);
      return (capture[0], groups[0] ?? []);
    });

    if (damage.Combined is null && tanking.Combined is null && healing.Combined is null) return null;

    bool CanHavePage(string name) => !string.IsNullOrEmpty(name) && !ParserUtil.IsUnattributedName(name)
      && !Labels.IsUnassignedOwner(name) && scope.Board.Kind(name) is not (IdentityKind.Npc or IdentityKind.Spell);

    // One recipient walk serves both the tanking column and all player pages, including recipients who never tanked.
    var received = healing.Combined is { } heals ? healingBuilder.CollectReceived(heals.RaidStats, stop: request.Stop)
      : new HealingStatsBuilder.ReceivedHealIndex();

    var specials = scope.Annotations.Specials;
    var damageSection = Section(RaidReportLane.Damage, "Damage", damage.Combined, CanHavePage, specials,
      assignedGroups: scope.Options.DamageGroups);
    var healingSection = Section(RaidReportLane.Healing, "Healing", healing.Combined, CanHavePage, specials);
    var tankingSection = Section(RaidReportLane.Tanking, "Tanking", tanking.Combined, CanHavePage, specials, received.Totals);

    /*
     * Each lane walks its own accepted records twice: once for the ranked names, once for the raid total. A walk keeps
     * its cursor on the collection (the law in RecordGroupCollections), so a second pass needs a second collection over the
     * same record groups - which is cheap here, because the groups themselves are the board's own lists.
     */
    Func<RecordGroupCollection> damageWalk = () => damageBuilder.CreateChartWalk(damage.Groups);
    Func<RecordGroupCollection> healingWalk = () => new HealGroupCollection(healing.Groups);
    Func<RecordGroupCollection> tankingWalk = () => new TankGroupCollection(tanking.Groups, scope.Options.TankDamageType);

    damageSection = WithCharts(damageSection,
      Chart($"Top {ChartSeriesLimit} by damage dealt", "Damage dealt per second", damageSection, damageWalk(), chartWindows, request.Stop),
      Chart(AggregateWord(RaidReportLane.Damage), "Damage dealt per second by every name", damageSection, damageWalk(), chartWindows, request.Stop, aggregate: true));
    healingSection = WithCharts(healingSection,
      Chart($"Top {ChartSeriesLimit} by healing done", "Effective healing per second", healingSection, healingWalk(), chartWindows, request.Stop),
      Chart(AggregateWord(RaidReportLane.Healing), "Effective healing per second by every name", healingSection, healingWalk(), chartWindows, request.Stop, aggregate: true));
    tankingSection = WithCharts(tankingSection,
      Chart($"Top {ChartSeriesLimit} by damage taken", "Damage taken per second", tankingSection, tankingWalk(), chartWindows, request.Stop),
      Chart(AggregateWord(RaidReportLane.Tanking), "Damage taken per second by every name", tankingSection, tankingWalk(), chartWindows, request.Stop, aggregate: true));

    var spellResult = SpellGroups(request);
    var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    CollectNames(damageSection, names);
    CollectNames(healingSection, names);
    CollectNames(tankingSection, names);
    names.UnionWith(received.ByName.Keys);
    foreach (var group in spellResult.Groups) names.UnionWith(group.Players.Select(player => player.Name));
    names.RemoveWhere(name => !CanHavePage(name));

    var pages = PlayerPages(names, damage.Combined, healing.Combined, tanking.Combined, received, spellResult.ClassContexts,
      scope.Board.Kind, request.Stop);

    return new RaidReportData
    {
      Title = string.IsNullOrWhiteSpace(request.Title) ? DefaultTitle(fightRows) : request.Title,
      FightCount = fightRows.Count,
      Fights = fightRows,
      FromTime = fromTime,
      ToTime = toTime,
      CombatSeconds = input.AllRanges.GetTotal(),
      FilterGroups = scope.Options.FilterGroups(),
      Damage = damageSection,
      GroupView = GroupDamage(damage.Combined, damageSection),
      Healing = healingSection,
      Tanking = tankingSection,
      SpellClasses = spellResult.Groups,
      Players = pages,
      Deaths = scope.Annotations.Deaths
    };
  }

  // ---------------------------------------------------------------- boards

  /// <summary>One lane's answer: its table and the record groups its chart walks.</summary>
  private sealed class BoardResult
  {
    internal CombinedStats? Combined;

    /// <summary>The accepted record groups of that build — the same list its own chart event walks.</summary>
    internal List<List<ActionGroup>> Groups = [];
  }

  /*
   * One board, one private builder instance, nothing published to a pane. `BuildTotalStats` is traced like any other
   * build and carries the door's own words ("HTML raid report"), so the log can tell an export from a click
   * (StatsBuildTrace). The event handler keeps only the completion event: the STARTED one has no table in it.
   */
  private static BoardResult RunBoard(RaidReportRequest request, string lane,
    Func<GenerateStatsOptions, (StatsGenerationEvent? Done, List<List<ActionGroup>> Groups)> run)
  {
    request.Stop.ThrowIfCancellationRequested();
    var options = new GenerateStatsOptions
    {
      Source = SourceLabel,
      AllRanges = request.Scope.Input.AllRanges,
      SessionId = request.SessionId,
      Scope = request.Scope.Board,
      Stop = request.Stop
    };
    options.Npcs.AddRange(request.Scope.Input.Fights);

    var (done, groups) = run(options);
    if (options.BuildFailed) throw new InvalidOperationException($"The raid report's {lane} board failed to build.");
    return new BoardResult { Combined = done?.CombinedStats, Groups = groups };
  }

  // ---------------------------------------------------------------- sections

  private static RaidSummarySection Section(RaidReportLane lane, string title, CombinedStats? stats,
    Func<string, bool> canHavePage, IReadOnlyDictionary<string, string> specials, IReadOnlyDictionary<string, long>? received = null,
    IReadOnlyDictionary<string, int>? assignedGroups = null)
  {
    var rows = new List<RaidReportRow>();
    if (stats?.StatsList is { Count: > 0 } list)
    {
      var rank = 0;
      foreach (var player in list.OrderByDescending(row => row.Total)
        .ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.Name, StringComparer.Ordinal))
      {
        RaidReportRow[] contributors = lane == RaidReportLane.Damage && stats.Children.TryGetValue(player.CreditRow, out var children)
          ? [.. children.Select(child => ToRow(child, 0, []))] : [];
        rows.Add(ToRow(player, ++rank, contributors));
      }
    }

    return new RaidSummarySection
    {
      Lane = lane,
      Title = title,
      GrandTotal = stats?.RaidStats?.Total ?? 0,
      Rows = rows,
      Note = rows.Count == 0 ? "Nothing in this selection produced a row on this board." : null
    };

    RaidReportRow ToRow(PlayerStats player, int rank, RaidReportRow[] contributors)
    {
      var rowId = !player.IsTopLevel || player.CreditRow.IsEmpty ? DamageCreditId.Actor(player.Name) : player.CreditRow;
      var personName = player.OrigName ?? rowId.Person;
      var person = canHavePage(personName);
      var group = assignedGroups?.GetValueOrDefault(personName) ?? 0;
      return MetricRow(player, lane) with
      {
        Rank = rank,
        Name = player.Name,
        RowId = rowId,
        ShowsPets = rowId.Kind == DamageCreditRowKind.OwnerCombined,
        IsPlayer = person,
        PlayerKey = person ? RaidReportId.PlayerKey(personName) : null,
        PagePerson = person ? personName : null,
        Group = group is >= 1 and <= 12 ? group : 0,
        ReceivedHealing = received?.GetValueOrDefault(player.Name),
        Specials = specials.GetValueOrDefault(personName),
        Contributors = contributors
      };
    }
  }

  private static RaidReportRow MetricRow(PlayerStats player, RaidReportLane lane) => new()
  {
    Name = player.Name,
    ClassName = string.IsNullOrEmpty(player.ClassName) ? null : player.ClassName,
    Total = player.Total,
    Seconds = player.TotalSeconds,
    Rate = player.Dps,
    RaidRate = player.Sdps,
    PercentOfRaid = player.PercentOfRaid,
    Hits = player.Hits,
    Max = player.Max,
    BestSec = player.BestSec,
    Average = player.Avg,
    CritRate = player.CritRate,
    PotentialHealing = lane == RaidReportLane.Healing ? player.Potential : 0,
    Overhealing = lane == RaidReportLane.Healing ? player.Extra : 0,
    OverhealingRate = lane == RaidReportLane.Healing ? player.ExtraRate : 0
  };

  private static RaidSummarySection? GroupDamage(CombinedStats? stats, RaidSummarySection damage)
  {
    if (stats is null || !damage.Rows.Any(row => row.Group > 0)) return null;

    var byRow = stats.StatsList.ToDictionary(row => row.CreditRow);
    var groups = new List<RaidReportRow>();
    foreach (var members in damage.Rows.GroupBy(row => row.Group))
    {
      var group = new GroupEntry { Name = StatsUtil.RaidGroupName(members.Key) };
      group.Members.AddRange(members.Select(member => byRow[member.RowId]));
      StatsUtil.CalculateRaidGroup(group, stats.RaidStats);
      groups.Add(MetricRow(group, RaidReportLane.Damage) with
      {
        Group = members.Key,
        Contributors = [.. members.Select(member => member with { Rank = 0, Contributors = [] })]
      });
    }

    return new RaidSummarySection
    {
      Lane = RaidReportLane.Damage,
      Title = "DPS Group View",
      GrandTotal = damage.GrandTotal,
      Rows = [.. groups.OrderByDescending(row => row.Total).ThenBy(row => row.Group)
        .Select((row, index) => row with { Rank = index + 1 })]
    };
  }

  private static RaidSummarySection WithCharts(RaidSummarySection section, RaidReportChart? chart, RaidReportChart? raidChart) => new()
  {
    Lane = section.Lane,
    Title = section.Title,
    GrandTotal = section.GrandTotal,
    Rows = section.Rows,
    Chart = chart,
    RaidChart = raidChart,
    Note = section.Note
  };

  private static void CollectNames(RaidSummarySection section, HashSet<string> names)
  {
    foreach (var row in section.Rows)
      if (row.PagePerson is { } pagePerson) names.Add(pagePerson);
  }

  // ---------------------------------------------------------------- charts

  private static RaidReportChart? Chart(string title, string unitWord, RaidSummarySection section, RecordGroupCollection walk,
    List<TimeSegment> windows, CancellationToken stop, bool aggregate = false)
  {
    if (section.Rows.Count == 0 || windows.Count == 0) return null;

    /*
     * Ranked mode keeps one builder per top-ranked name; aggregate mode keeps one builder for everything the walk hands out.
     * Either way a record is read once and aggregated inside the loop - the walk reuses its DataPoint (RecordGroupCollections).
     */
    var ranked = aggregate ? [] : section.Rows.Take(ChartSeriesLimit).ToList();
    var builders = ranked.ToDictionary(row => row.RowId, row => new ChartSeriesBuilder(row.Name, row.Name, row.RowId));
    var every = aggregate ? new ChartSeriesBuilder(title) : null;

    foreach (var point in walk)
    {
      stop.ThrowIfCancellationRequested();
      var isCrit = LineModifiersParser.IsCrit(point.ModifiersMask);
      var isTwincast = LineModifiersParser.IsTwincast(point.ModifiersMask);
      var isHit = !NonHitTypes.Contains(point.Type ?? string.Empty);

      every?.Add(point, isCrit, isTwincast, isHit);
      // The walk carries its row identity; the summary row owns its display label and expected total.
      var rowId = point.RowCredit.IsEmpty ? DamageCreditId.Actor(point.Name) : point.RowCredit;
      if (builders.TryGetValue(rowId, out var builder)) builder.Add(point, isCrit, isTwincast, isHit);
    }

    var through = windows[^1].EndTime;

    if (every is not null)
    {
      every.Finish();
      var raidTotal = every.Points.Sum(point => point.TotalPerSecond);
      if (raidTotal != section.GrandTotal)
      {
        throw new InvalidOperationException(
            $"The raid report's {section.Title} raid line sums to {raidTotal}, where its table totals {section.GrandTotal}.");
      }

      return every.Points.Count == 0 ? null : new RaidReportChart
      {
        Title = title,
        UnitWord = unitWord,
        FromTime = windows[0].BeginTime,
        ToTime = through,
        WindowSeconds = RollingWindow.Seconds,
        Aggregate = true,
        Series =
        [
          new RaidReportSeries
          {
            Name = "Raid total",
            TotalAmount = raidTotal,
            Points = ChartPoints(every, through, windows, stop)
          }
        ]
      };
    }

    var series = new List<RaidReportSeries>(ranked.Count);
    foreach (var row in ranked)
    {
      var builder = builders[row.RowId];
      builder.Finish();
      var total = builder.Points.Sum(point => point.TotalPerSecond);
      if (total != row.Total) throw new InvalidOperationException($"The raid report's {section.Title} chart disagrees with its summary.");
      if (builder.Points.Count == 0) continue;

      series.Add(new RaidReportSeries
      {
        Name = row.Name,
        RowId = row.RowId,
        ShowsPets = row.ShowsPets,
        PagePerson = row.PagePerson,
        PlayerKey = row.PlayerKey,
        TotalAmount = total,
        Points = ChartPoints(builder, through, windows, stop)
      });
    }

    return series.Count == 0 ? null : new RaidReportChart
    {
      Title = title,
      UnitWord = unitWord,
      FromTime = windows[0].BeginTime,
      ToTime = through,
      WindowSeconds = RollingWindow.Seconds,
      Series = series
    };
  }

  private static List<RaidReportPoint> ChartPoints(ChartSeriesBuilder builder, double through,
    List<TimeSegment> windows, CancellationToken stop)
  {
    var points = new List<RaidReportPoint>();
    var window = 0;
    var lastWindow = -1;
    foreach (var point in ChartRollingSeries.Build(builder.Points, through))
    {
      stop.ThrowIfCancellationRequested();
      while (window < windows.Count && windows[window].EndTime < point.CurrentTime) window++;
      if (window >= windows.Count) break;
      if (point.CurrentTime < windows[window].BeginTime) continue;
      points.Add(new RaidReportPoint(point.CurrentTime, point.RollingTotal, point.RollingDps, window != lastWindow));
      lastWindow = window;
    }

    return points;
  }

  // ---------------------------------------------------------------- spells

  /// <summary>The spell walk's result plus the classes each actor was seen wearing inside these windows.</summary>
  private sealed record SpellResult(List<RaidSpellClassGroup> Groups, Dictionary<string, SortedSet<string>> ClassContexts);

  private static SpellResult SpellGroups(RaidReportRequest request)
  {
    var classContexts = new Dictionary<string, SortedSet<string>>(StringComparer.OrdinalIgnoreCase);
    var scope = request.Scope;

    // Sparse counts by class group and the same spell family word the Spell Counts pane displays.
    var casts = new Dictionary<(string, string), Dictionary<string, uint>>(SpellKeyComparer.Instance);
    var interrupts = new Dictionary<(string, string), Dictionary<string, uint>>(SpellKeyComparer.Instance);
    var received = new Dictionary<(string, string), Dictionary<string, uint>>(SpellKeyComparer.Instance);
    var columns = new Dictionary<string, Dictionary<string, string?>>(StringComparer.OrdinalIgnoreCase);

    SpellCountBuilder.WalkReportSpells(scope.Input.AllRanges, scope.Spells, scope.Board.ClassAt, (spell, data) =>
    {
      if (!scope.IsSpellParticipant(spell.Actor)) return;

      var className = scope.Board.ClassAt(spell.Actor, spell.Time);
      var group = scope.Board.Kind(spell.Actor) == IdentityKind.Merc ? MercenaryGroupWord
        : string.IsNullOrEmpty(className) ? UnknownClassWord : className;
      Note(columns, classContexts, spell.Actor, group, className);
      AddCell(spell.Received ? received : spell.Interrupted ? interrupts : casts, (group, data.NameAbbrv), spell.Actor);
    }, request.Stop);

    if (columns.Count == 0) return new SpellResult([], classContexts);

    var result = new List<RaidSpellClassGroup>(columns.Count);
    foreach (var entry in columns.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
    {
      var players = entry.Value
        .Select(member => new RaidSpellColumn(member.Key, member.Value))
        .OrderBy(column => column.Name, StringComparer.OrdinalIgnoreCase)
        .ToList();
      var castRows = MatrixRows(casts, interrupts, entry.Key);
      var receivedRows = MatrixRows(received, null, entry.Key);
      result.Add(new RaidSpellClassGroup
      {
        ClassName = entry.Key,
        Players = players,
        Casts = castRows,
        Received = receivedRows,
        CastTotal = castRows.Sum(row => row.Total),
        ReceivedTotal = receivedRows.Sum(row => row.Total),
        InterruptedTotal = castRows.Sum(row => row.Interrupted)
      });
    }

    return new SpellResult(result, classContexts);
  }

  // A persona swap puts one actor in two matrices; the column key is (class group, name).
  private static void Note(Dictionary<string, Dictionary<string, string?>> columns,
    Dictionary<string, SortedSet<string>> contexts, string name, string group, string className)
  {
    if (!columns.TryGetValue(group, out var members))
      columns[group] = members = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
    members[name] = string.IsNullOrEmpty(className) ? null : className;

    if (string.IsNullOrEmpty(className)) return;

    if (!contexts.TryGetValue(name, out var seen)) contexts[name] = seen = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
    seen.Add(className);
  }

  private static void AddCell(Dictionary<(string Group, string Spell), Dictionary<string, uint>> cells,
    (string Group, string Spell) key, string name)
  {
    if (!cells.TryGetValue(key, out var row)) cells[key] = row = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
    row.TryGetValue(name, out var count);
    row[name] = count + 1u;
  }

  private static IReadOnlyList<RaidSpellRow> MatrixRows(
    Dictionary<(string Group, string Spell), Dictionary<string, uint>> cells,
    Dictionary<(string Group, string Spell), Dictionary<string, uint>>? interrupts, string group)
  {
    var keys = new HashSet<(string Group, string Spell)>(SpellKeyComparer.Instance);
    keys.UnionWith(cells.Keys.Where(key => string.Equals(key.Group, group, StringComparison.OrdinalIgnoreCase)));
    if (interrupts is not null)
      keys.UnionWith(interrupts.Keys.Where(key => string.Equals(key.Group, group, StringComparison.OrdinalIgnoreCase)));

    var rows = new List<RaidSpellRow>(keys.Count);
    foreach (var key in keys)
    {
      var byPlayer = cells.GetValueOrDefault(key);
      var interrupted = interrupts?.GetValueOrDefault(key);
      rows.Add(new RaidSpellRow
      {
        Spell = key.Spell,
        Total = byPlayer?.Values.Sum(count => (long)count) ?? 0,
        Interrupted = interrupted?.Values.Sum(count => (long)count) ?? 0,
        ByPlayer = byPlayer ?? EmptySpellCells,
        InterruptedByPlayer = interrupted ?? EmptySpellCells
      });
    }

    return [.. rows.OrderByDescending(row => row.Total).ThenBy(row => row.Spell, StringComparer.OrdinalIgnoreCase)];
  }

  private static readonly IReadOnlyDictionary<string, uint> EmptySpellCells = new Dictionary<string, uint>();

  // ---------------------------------------------------------------- player pages

  private static IReadOnlyList<RaidPlayerReport> PlayerPages(ICollection<string> names,
    CombinedStats? damage, CombinedStats? healing, CombinedStats? tanking,
    HealingStatsBuilder.ReceivedHealIndex received, Dictionary<string, SortedSet<string>> classContexts,
    Func<string, IdentityKind> kindAt, CancellationToken stop)
  {
    var damageRows = RowMap(damage);
    var healingRows = RowMap(healing);
    var tankRows = RowMap(tanking);

    var pages = new List<RaidPlayerReport>();
    foreach (var name in names)
    {
      stop.ThrowIfCancellationRequested();

      // A person's page is their own row, or the combined "+Pets" row when the board folded one up for them.
        damageRows.TryGetValue(name, out var damageRow);
      healingRows.TryGetValue(name, out var healingRow);
      tankRows.TryGetValue(name, out var tankRow);

      received.ByName.TryGetValue(name, out var receivedRow);
      received.Totals.TryGetValue(name, out var receivedTotal);

      var kind = kindAt(name);
      var contexts = classContexts.TryGetValue(name, out var seen)
        ? [.. seen]
        : Array.Empty<string>();
      var className = damageRow?.ClassName ?? healingRow?.ClassName ?? tankRow?.ClassName;

      pages.Add(new RaidPlayerReport
      {
        Key = RaidReportId.PlayerKey(name),
        Name = name,
        ClassName = string.IsNullOrEmpty(className) ? contexts.FirstOrDefault() : className,
        ClassContexts = contexts,
        DamageDone = damageRow?.Total ?? 0,
        DamageTaken = tankRow?.Total ?? 0,
        HealingDone = healingRow?.Total ?? 0,
        HealingReceived = receivedTotal,
        DamageDealt = Breakdown(damageRow, damage, damage?.RaidStats),
        DamageTakenBreakdown = Breakdown(tankRow, tanking, tanking?.RaidStats),
        HealingDoneBreakdown = BreakdownRows(healingRow?.SubStats),
        HealingDoneByTarget = BreakdownRows(healingRow?.SubStats2),
        Healers = BreakdownRows(receivedRow?.SubStats2),
        ReceivedSpells = BreakdownRows(receivedRow?.SubStats),
        Note = kind switch
        {
          IdentityKind.Pet => "Pet",
          IdentityKind.Merc => "Mercenary",
          IdentityKind.Unknown => "This name took part in the report; the identity rules did not place it.",
          _ => null
        }
      });
    }

    return [.. pages
      .OrderByDescending(page => page.DamageDone)
      .ThenByDescending(page => page.HealingDone)
      .ThenBy(page => page.Name, StringComparer.OrdinalIgnoreCase)];
  }

  private static Dictionary<string, PlayerStats> RowMap(CombinedStats? stats)
  {
    var map = new Dictionary<string, PlayerStats>(StringComparer.OrdinalIgnoreCase);
    if (stats is null) return map;

    foreach (var row in stats.StatsList) map[PageName(row)] = row;

    // A participant has one page, even when its hits appear under multiple owners. Never mutate a board row.
    var merged = new HashSet<PlayerStats>();
    foreach (var children in stats.Children.Values)
    {
      foreach (var child in children)
      {
        var pageName = PageName(child);
        if (string.IsNullOrEmpty(child.Name) || map.TryAdd(pageName, child)) continue;
        var row = map[pageName];
        // A combined owner row already contains that actor's own credited contributions. Do not read them twice.
        if (row.IsTopLevel && row.CreditRow.Kind == DamageCreditRowKind.OwnerCombined) continue;
        if (!merged.Contains(row))
        {
          var aggregate = StatsUtil.CreatePlayerStats(pageName);
          aggregate.ClassName = child.ClassName;
          AddContributor(aggregate, row);
          merged.Add(aggregate);
          map[pageName] = row = aggregate;
        }
        AddContributor(row, child);
      }
    }
    foreach (var row in merged) StatsUtil.UpdateCalculations(row, stats.RaidStats);

    return map;

    static void AddContributor(PlayerStats row, PlayerStats contributor)
    {
      StatsUtil.MergeStats(row, contributor);
      foreach (var sub in contributor.SubStats) StatsUtil.MergeStats(row.SubStatOf(sub.Name, sub.Type), sub);
    }
  }

  private static string PageName(PlayerStats row) =>
    row.IsTopLevel && !row.CreditRow.IsEmpty ? row.CreditRow.Person : row.OrigName ?? row.Name;

  // Combined rows hold totals only; expand their contributors to get spell detail without counting the parent again.
  private static IReadOnlyList<RaidBreakdownRow> Breakdown(PlayerStats? row, CombinedStats? source, PlayerStats? raidStats)
  {
    if (row is null) return [];

    var contributors = source is not null && source.Children.TryGetValue(row.CreditRow, out var children) && children.Count > 0
      ? [.. children]
      : new[] { row };
    if (contributors.All(contributor => contributor.SubStats.Count == 0)) return [];

    var groups = new DamageBreakdownGroups(raidStats ?? row, contributors);
    return [.. contributors.Select(contributor => ContributorRow(contributor, groups))];
  }

  private static RaidBreakdownRow ContributorRow(PlayerStats contributor, DamageBreakdownGroups groups) => new()
  {
    Name = contributor.Name,
    Total = contributor.Total,
  /// <summary>A DD/DoT/Proc group and the spells under it (the breakdown grid's own second and third level).</summary>
    Hits = contributor.Hits,
    Max = contributor.Max,
    Percent = contributor.PercentOfRaid,
    Children = [.. groups.ChildrenOf(contributor).Select(group => GroupRow(group, groups))],
  };

  private static RaidBreakdownRow GroupRow(PlayerSubStats group, DamageBreakdownGroups groups) => new()
  {
    Name = string.IsNullOrEmpty(group.Name) ? UnnamedRowWord : group.Name,
    Type = group.Type,
    IsGroup = true,
    Total = group.Total,
    Hits = group.Hits,
    Max = group.Max,
    Percent = group.Percent,
    Children = [.. groups.ChildrenOf(group).Select(BreakdownRow)],
  };

  private static IReadOnlyList<RaidBreakdownRow> BreakdownRows(List<PlayerSubStats>? subStats) =>
    subStats is null || subStats.Count == 0
      ? []
      : [.. subStats.Select(BreakdownRow).OrderByDescending(row => row.Total)];

  private static RaidBreakdownRow BreakdownRow(PlayerSubStats sub) => new()
  {
    Name = string.IsNullOrEmpty(sub.Name) ? UnnamedRowWord : sub.Name,
    Type = sub.Type,
    IsGroup = sub is SubStatsBreakdown,
    Total = sub.Total,
    Hits = sub.Hits,
    Max = sub.Max,
    Percent = sub.Percent,
    Children = [.. sub.SubSubStats.Select(BreakdownRow)]
  };

  // ---------------------------------------------------------------- small shared rules

  private static string DefaultTitle(IReadOnlyList<RaidReportFight> fights)
  {
    var names = fights.Select(fight => fight.Name).Distinct().ToList();
    return names.Count > 4 ? string.Join(", ", names.Take(4)) + " …" : string.Join(", ", names);
  }

  /// <summary>(group, spell family) keys match word-insensitively, so one family cannot split into two rows.</summary>
  private sealed class SpellKeyComparer : IEqualityComparer<(string Group, string Spell)>
  {
    internal static readonly SpellKeyComparer Instance = new();

    public bool Equals((string Group, string Spell) a, (string Group, string Spell) b) =>
      string.Equals(a.Group, b.Group, StringComparison.OrdinalIgnoreCase) &&
      string.Equals(a.Spell, b.Spell, StringComparison.OrdinalIgnoreCase);

    public int GetHashCode((string Group, string Spell) value) =>
      HashCode.Combine(value.Group.ToLowerInvariant(), value.Spell.ToLowerInvariant());
  }
}
