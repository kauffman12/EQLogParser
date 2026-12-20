#nullable enable annotations

using log4net;
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;

namespace EQLogParser
{
  internal class DamageStatsBuilder(bool collectDamageSeconds = false)
  {
    internal static DamageStatsBuilder Instance = new(collectDamageSeconds: true);
    internal event Action<DataPointEvent> EventsUpdateDataPoint;
    internal event Action<StatsGenerationEvent> EventsGenerationStatus;

    private static readonly ILog Log = LogManager.GetLogger(MethodBase.GetCurrentMethod()?.DeclaringType);
    private readonly object _lock = new();
    private readonly Dictionary<int, byte> _damageGroupIds = [];
    private readonly ConcurrentDictionary<string, int> _playerGroupAssignments = new();
    private readonly DamageOwnerRanges _activity = new();
    private DamageOwnerCredit _credit = new();

    private DamageValidator _chartFilter;
    private List<List<ActionGroup>> _allDamageGroups;
    private List<List<ActionGroup>> _damageGroups = [];
    private PlayerStats _raidTotals;
    private List<Fight> _selected;
    private StatsGenerationEvent _lastStatsEvent;
    private int _captureSessionId;
    private string _title;

    /*
     * Only the process-wide board listens for "the log closed", and it signs up exactly once - here, not in the
     * instance constructor.
     *
     * The instance constructor used to subscribe, which was fine while this class had exactly one instance. It no
     * longer has: DerivedTotals builds a throwaway scope per calculation (the damage meter asks about once a second),
     * and a constructor subscription on a short-lived object is a permanent one - the static event holds the delegate,
     * the delegate holds the builder, and the builder holds its groups, per-player dictionaries and generated stats.
     * Measured: ten overlay calculations left twenty subscribers behind through a full GC, about 118 KB of retained
     * heap each, growing for as long as the meter stayed open (and making every later clear walk thousands of
     * lock-taking handlers). See DerivedTotalsTest.ACalculationLeavesNothingWatchingTheClearSignal.
     *
     * A scoped builder has nothing to be cleared: nobody keeps its result, and the surface painting it blanks itself
     * when the session ends. The singleton's handler is kept verbatim - reset the boards, and drop group assignments
     * only when the server of the opened log changed.
     */
    static DamageStatsBuilder()
    {
      Instance.ClearedByActiveData();
    }

    private void ClearedByActiveData()
    {
      CombatEvents.ActiveDataCleared += (bool serverChanged) =>
      {
        lock (_lock)
        {
          Reset();

          // The published event holds its own references to the record groups.
          _lastStatsEvent = null;

          if (serverChanged)
          {
            _playerGroupAssignments.Clear();
          }
        }
      };
    }

    internal StatsGenerationEvent GetLastStats()
    {
      lock (_lock)
      {
        return _lastStatsEvent;
      }
    }

    internal void SetPlayerAssignedGroup(string playerName, int assignedGroup)
    {
      if (string.IsNullOrEmpty(playerName))
        return;

      if (assignedGroup >= 0 && assignedGroup <= 12)
      {
        _playerGroupAssignments[playerName] = assignedGroup;
      }
      else
      {
        _playerGroupAssignments.TryRemove(playerName, out _);
      }
    }

    /*
     * Traced wrapper: every build of this board gets a line naming its door and its cost (see StatsBuildTrace). The body below is
     * unchanged apart from the name — re-slicing the groups already in hand, which is what the panes' own dials ask for.
     */
    internal void RebuildTotalStats(GenerateStatsOptions options, bool reset = false)
    {
      options.BuildFailed = false;
      var trace = StatsBuildTrace.Begin("damage", options.Source, "re-slice", options.BuildGroup);
      try
      {
        RebuildTotalStatsCore(options, reset, trace);
      }
      finally
      {
        StatsBuildTrace.End(trace, $"window {options.MinSeconds}..{options.MaxSeconds} reset={reset}");
      }
    }

    private void RebuildTotalStatsCore(GenerateStatsOptions options, bool reset, in StatsBuildTrace.Handle trace)
    {
      if (EventsGenerationStatus?.GetInvocationList().Length > 0)
      {
        lock (_lock)
        {
          ChartDataGeneration = trace.Seq;
          if (reset)
          {
            _damageGroups = _allDamageGroups ?? [];
          }

          if (_damageGroups.Count > 0)
          {
            FireNewStatsEvent();
            ComputeDamageStats(options, trace);
          }
        }
      }
    }

    internal void BuildTotalStats(GenerateStatsOptions options)
    {
      options.BuildFailed = false;
      var trace = StatsBuildTrace.Begin("damage", options.Source, "full", options.BuildGroup);
      try
      {
    // Traced wrapper (see StatsBuildTrace): the door label comes in on the options, the cost and the record count go out on the line.
        BuildTotalStatsCore(options, trace);
      }
      finally
      {
        StatsBuildTrace.End(trace, $"npcs={options.Npcs.Count} window {options.MinSeconds}..{options.MaxSeconds}");
      }
    }

    private void BuildTotalStatsCore(GenerateStatsOptions options, in StatsBuildTrace.Handle trace)
    {
      lock (_lock)
      {
        ChartDataGeneration = trace.Seq;
        try
        {
          _captureSessionId = options.SessionId;
          FireNewStatsEvent();
          Reset();

          _lastStatsEvent = null;
          _selected = [.. options.Npcs];
          _selected.Sort(static (a, b) => a.Id.CompareTo(b.Id));

          /*
           * The title comes from the SORTED selection, never from `options.Npcs[0]`. The sort above is the legacy law - a
           * selection's fights are counted in time order, and row ids are handed out in the fight list's own display order
           * (`published[i].Id = i + 1`), so the lowest id IS the first row of the list. Reading element zero of the caller's
           * raw input instead made the title a property of however the grid happened to enumerate its selection: a whole-capture
           * select-all then printed a different NPC every time (field report, `EQLogParser.log`: three select-alls over identical
           * rows, three titles), while legacy printed the top row 100% of the time because its selection arrived in list order.
           */
          _title = _selected.Count > 0 ? _selected[0].Name : null;

          var damageBlocks = new List<ActionGroup>();

          foreach (var fight in CollectionsMarshal.AsSpan(_selected))
          {
            damageBlocks.AddRange(fight.DamageBlocks);

            if (fight.GroupId > -1)
            {
              _damageGroupIds[fight.GroupId] = 1;
            }

            _raidTotals.Ranges.Add(new TimeSegment(fight.BeginDamageTime, fight.LastDamageTime));
            _activity.AddFight(fight);
          }

          // Once for the whole selection rather than once per fight: merging is idempotent, so adding the same spans
          // 4,452 times proved nothing and each proof cost a search. This is the raid row's "In-Raid %" denominator.
          //
          //
          // The null check is load-bearing and a test found it: an empty selection carries no AllRanges at all, and this line
          // used to sit inside the per-fight loop, where it never ran for nobody. Nothing would throw louder than a board that
          // simply reports nothing — the catch below swallows what happens here.
          if (options.AllRanges is not null)
          {
            _raidTotals.AllRanges.Add(options.AllRanges.TimeSegments);
          }

          damageBlocks.Sort((a, b) => a.BeginTime.CompareTo(b.BeginTime));

          if (damageBlocks.Count != 0)
          {
            _raidTotals.TotalSeconds = _raidTotals.MaxTime = _raidTotals.Ranges.GetTotal();

            var rangeIndex = 0;
            var newBlock = new List<ActionGroup>();

            /*
             * Grouping by REFERENCE. The blocks handed here are `Fight.DamageBlocks` — already ActionGroups, already one per
             * second of that fight — and copying every one of them (a fresh list of up to a few hundred record references per
             * second of the raid) measured MORE expensive than counting them all: groups 1196 ms against walk 822 ms on the
             * the name-heavy capture. Nothing in the app mutates a finished group's Actions (the healing builder builds its own;
             * the timeline chart and the validators only read), so a block that stands alone in its second joins the group as
             * the object it already is, and a block is still built only where two fights really did share a second.
             *
             * That also closes a drop the copying hid: after a group boundary flushed `newBlock`, a block whose second equalled
             * the previous one went to `newBlock.LastOrDefault()` on an EMPTY list — null, and its records vanished from the
             * board while still updating pet mapping. Runs are peeled here instead, so every block lands somewhere.
             */
            for (var i = 0; i < damageBlocks.Count;)
            {
              options.Stop.ThrowIfCancellationRequested();
              var blockTime = damageBlocks[i].BeginTime;

              if (_raidTotals.Ranges.TimeSegments.Count > rangeIndex && blockTime > _raidTotals.Ranges.TimeSegments[rangeIndex].EndTime)
              {
                rangeIndex++;
                if (newBlock.Count > 0)
                {
                  _damageGroups.Add(newBlock);
                }

                newBlock = [];
              }

              if (i + 1 < damageBlocks.Count && damageBlocks[i + 1].BeginTime == blockTime)
              {
                // Parallel fights: one entry per second is what the chart's buckets and the sub-stat keys assume, so this run
                // becomes a single joined block. The only allocation left in this phase.
                var joined = new ActionGroup { BeginTime = blockTime };
                while (i < damageBlocks.Count && damageBlocks[i].BeginTime == blockTime)
                {
                  var run = damageBlocks[i++];
                  joined.Actions.AddRange(run.Actions);

                  foreach (var action in run.Actions)
                  {
                    if (action is DamageRecord record)
                    {
                      UpdatePetMapping(record, blockTime);
                    }
                  }
                }

                newBlock.Add(joined);
              }
              else
              {
                var single = damageBlocks[i++];
                newBlock.Add(single);

                foreach (var action in single.Actions)
                {
                  if (action is DamageRecord record)
                  {
                    UpdatePetMapping(record, blockTime);
                  }
                }
              }
            }

            _damageGroups.Add(newBlock);
            _credit.Finish(options.Scope?.Owner ?? DamageOwnerEvidence.SavedLookup);
            _activity.Partition(_selected, _credit, options.Stop);

            StatsBuildTrace.Stage(trace, "groups");
            ComputeDamageStats(options, trace);
          }
          else if (_selected == null || _selected.Count == 0)
          {
            FireNoDataEvent(options, "NONPC");
          }
          else
          {
            FireNoDataEvent(options, "NODATA");
          }
        }
        catch (Exception ex)
        {
          options.Stop.ThrowIfCancellationRequested();
          options.BuildFailed = true;
          Log.Error(ex);
          if (StatsBuildTrace.FailFast)
            throw;   // tests: a swallowed builder throw is an empty board, not a failed run
        }
      }
    }

    // Stamp each build so the chart can reuse only aggregates from the same generation.
    internal long ChartDataGeneration { get; private set; } = -1;

    internal void FireChartEvent(string action, List<PlayerStats> selected = null, List<GroupEntry> selectedGroups = null)
    {
      lock (_lock)
      {
        var de = new DataPointEvent
        {
          Action = action, DataGeneration = ChartDataGeneration,
          Iterator = CreateChartWalk(_damageGroups)
        };
        // send update

        if (selected is not null)
        {
          de.Selected.AddRange(selected);
        }

        if (selectedGroups is not null)
        {
          de.SelectedGroups.AddRange(selectedGroups);
        }

        EventsUpdateDataPoint?.Invoke(de);
      }
    }

    // The dispatcher may walk this after a newer build; bind the credit instance, list and filter now.
    internal DamageGroupCollection CreateChartWalk(List<List<ActionGroup>> groups) =>
      new(groups, _chartFilter, _credit.Credit);

    private void ComputeDamageStats(GenerateStatsOptions options, in StatsBuildTrace.Handle trace)
    {
      lock (_lock)
      {
        _lastStatsEvent = null;
        if (_raidTotals is not null)
        {
          var childrenStats = new Dictionary<DamageCreditId, Dictionary<DamageContributorId, PlayerStats>>();
          var topLevelStats = new Dictionary<DamageCreditId, PlayerStats>();
          var combinedRows = new Dictionary<DamageCreditId, PlayerStats>();
          var damageValidator = options.Scope?.Damage ?? new DamageValidator(
            AppSettings.IsAssassinateDamageEnabled, AppSettings.IsBaneDamageEnabled, AppSettings.IsDamageShieldDamageEnabled,
            AppSettings.IsFinishingBlowDamageEnabled, AppSettings.IsHeadshotDamageEnabled, AppSettings.IsSlayUndeadDamageEnabled);
          // A shared pet has one contributor row per credited owner.
          var contributors = new Dictionary<DamageContributorId, PlayerStats>();
          // Preserve relative creation order of contributors and aggregate rows for equal-total ranks.
          var allRows = new List<(PlayerStats Stats, string? Owner)>();

          // always start over
          _raidTotals.Total = 0;
          _raidTotals.MaxBeginTime = double.NaN;
          _raidTotals.MinBeginTime = double.NaN;
          var startTime = double.NaN;
          var stopTime = double.NaN;

          try
          {
            if ((options.MaxSeconds > -1 && options.MaxSeconds < _raidTotals.MaxTime && !options.MaxSeconds.Equals((long)_raidTotals.TotalSeconds)) ||
              (options.MinSeconds > 0 && options.MinSeconds < _raidTotals.MaxTime))
            {
              StatsUtil.UpdateMinMaxTimes(_raidTotals, options, out startTime, out stopTime);

              var filteredGroups = new List<List<ActionGroup>>();
              _allDamageGroups.ForEach(group =>
              {
                var filteredBlocks = new List<ActionGroup>();
                group.ForEach(block =>
                {
                  if ((double.IsNaN(startTime) || block.BeginTime >= startTime) && (double.IsNaN(stopTime) || block.BeginTime <= stopTime))
                  {
                    filteredBlocks.Add(block);
                  }
                });

                if (filteredBlocks.Count > 0)
                {
                  filteredGroups.Add(filteredBlocks);
                }
              });

              _damageGroups = filteredGroups;
              _raidTotals.TotalSeconds = options.MaxSeconds - options.MinSeconds;
              _raidTotals.MinTime = options.MinSeconds;
            }
            else
            {
              _damageGroups = _allDamageGroups;
              _raidTotals.MinTime = 0;
              _raidTotals.TotalSeconds = _raidTotals.MaxTime;
            }

            StatsBuildTrace.Stage(trace, "window");

            var lastTime = double.NaN;
            var prevPlayerTimes = new Dictionary<PlayerStats, double>();

            /*
             * Identity is a question about a NAME; this walk was asking it per RECORD. A night holds a few hundred names and
             * millions of records, and every answer walks override -> timeline -> ledger with its own counted span on top.
             *
             * One answer per name per build is also MORE self-consistent than the per-record answer was. Nothing this walk
             * writes can change an answer (pet learnings go to PlayerRegistry, which KindAt deliberately does not consult),
             * while a derive session swapped in under a running build used to be able to split one player's night across two
             * different verdicts halfway through the board.
             */
            var petAnswers = new Dictionary<string, bool>();

            foreach (var group in CollectionsMarshal.AsSpan(_damageGroups))
            {
              var swings = new DamageSwingAccounting();
              foreach (var block in CollectionsMarshal.AsSpan(group))
              {
                options.Stop.ThrowIfCancellationRequested();
                foreach (var action in block.Actions)
                {
                  if (action is DamageRecord record)
                  {
                    var isValid = damageValidator.IsValid(record);
                    var ownership = _credit.Resolve(record);
                    var id = _credit.Credit(record.Attacker, ownership).Row;
                    var contributor = new DamageContributorId(record.Attacker, ownership.Owner);
                    if (!contributors.TryGetValue(contributor, out var stats))
                    {
                      contributors[contributor] = stats = StatsUtil.CreatePlayerStats(record.Attacker);
                      stats.CreditRow = id;
                      allRows.Add((stats, ownership.Owner));
                    }

                    if (record.Type == Labels.Bane && !isValid)
                    {
                      stats.BaneHits++;

                      if (combinedRows.TryGetValue(DamageCreditId.Combined(stats.OrigName), out var temp))
                      {
                        temp.BaneHits++;
                      }
                    }
                    else if (isValid)
                    {
                      // Per name, not per record (see petAnswers above). The empty-string stand-in keeps a record whose line
                      // never named an attacker out of dictionary-key business; IsPet answers Unknown/false either way.
                      var attackerKey = record.Attacker ?? string.Empty;
                      if (!petAnswers.TryGetValue(attackerKey, out var isAttackerPet))
                      {
                        petAnswers[attackerKey] = isAttackerPet = options.Scope is { } scope
                          ? scope.Kind(attackerKey) == IdentityKind.Pet : IdentityLookup.IsPet(record.Attacker);
                      }

                      var isNewFrame = StatsUtil.CheckNewFrame(prevPlayerTimes, stats, block.BeginTime);

                      _raidTotals.Total += record.Total;
                      var swing = swings.Observe(record, block.BeginTime);
                      StatsUtil.UpdateDamageStats(stats, record, isNewFrame, isAttackerPet, swing);
                      BusyTimePolicy.Note(stats, block.BeginTime);

                      var creditedStats = stats;
                      if (id.Kind == DamageCreditRowKind.Actor)
                      {
                        topLevelStats[id] = stats;
                        stats.IsTopLevel = true;
                      }
                      else
                      {
                        if (!combinedRows.TryGetValue(id, out var aggregatePlayerStats))
                        {
                          combinedRows[id] = aggregatePlayerStats = StatsUtil.CreatePlayerStats(id.DisplayName, id.Person);
                          aggregatePlayerStats.CreditRow = id;
                          allRows.Add((aggregatePlayerStats, null));
                        }
                        isNewFrame = StatsUtil.CheckNewFrame(prevPlayerTimes, aggregatePlayerStats, block.BeginTime);
                        StatsUtil.UpdateDamageStats(aggregatePlayerStats, record, isNewFrame, isAttackerPet, swing);
                        BusyTimePolicy.Note(aggregatePlayerStats, block.BeginTime);
                        topLevelStats[id] = aggregatePlayerStats;
                        creditedStats = aggregatePlayerStats;

                        if (!childrenStats.TryGetValue(id, out var children)) childrenStats[id] = children = [];
                        children.TryAdd(contributor, stats);

                        stats.IsTopLevel = false;
                      }

                      // Group View reads top-level credit, including zero-damage attempts for Busy.
                      if (collectDamageSeconds)
                      {
                        (creditedStats.DamageSeconds ??= new()).Add((long)block.BeginTime, record.Total);
                      }

                      var subStats = stats.SubStatOf(record.SubType, record.Type);
                      var critHits = subStats.CritHits;
                      StatsUtil.UpdateDamageStats(subStats, record, false, isAttackerPet, swing);

                      // don't count misses/dodges or where no damage was done; and a scoped build (options.CollectHitTotals) has
                      // no chart that could ever ask these rows, so it keeps no amounts at all (see GenerateStatsOptions).
                      if (record.Total > 0 && options.CollectHitTotals)
                      {
                        subStats.RecordHitTotal(record.Total, isCrit: subStats.CritHits > critHits);
                      }
                    }
                  }
                }

                lastTime = block.BeginTime;
              }
            }

            StatsBuildTrace.Stage(trace, "walk");

            _raidTotals.Dps = StatsUtil.RatePerSecond(_raidTotals.Total, _raidTotals.TotalSeconds);
            if (options.Scope is null) StatsUtil.PopulateSpecials(_raidTotals, true);

                        // The histogram is not built here: the walk keeps the amount and Attempt turns the list into counts when HitFreqChart asks.
            var expandedStats = new List<PlayerStats>();
            var uniqueClasses = new HashSet<string>();
            var playerClasses = new Dictionary<string, string>();
            // Time the contributors before their parents. The same attacker may have a separate row under each owner.
            foreach (var (child, owner) in allRows)
            {
              if (!child.IsTopLevel) BusyTimePolicy.Apply(child, _activity.Apply(child, owner, startTime, stopTime));
            }

            foreach (var (stats, owner) in allRows)
            {
              if (_playerGroupAssignments.TryGetValue(stats.OrigName, out var cachedGroup))
              {
                stats.AssignedGroup = cachedGroup;
              }

              if (stats.IsTopLevel && topLevelStats.TryGetValue(stats.CreditRow, out var top) && ReferenceEquals(top, stats))
              {
                TimeRange covered;
                if (childrenStats.TryGetValue(stats.CreditRow, out var children))
                {
                  var timeRange = new TimeRange();
                  foreach (var child in children.Values)
                  {
                    timeRange.Add(child.Ranges);
                    expandedStats.Add(child);
                    _raidTotals.ResistCounts.TryGetValue(child.Name, out var childResists);

                    StatsUtil.UpdateCalculations(child, _raidTotals, childResists);

                    if (stats.Total > 0)
                    {
                      child.Percent = (float)Math.Round(Convert.ToDouble(child.Total) / stats.Total * 100, 2);
                    }

                    if (_raidTotals.Specials.TryGetValue(child.Name, out var special1))
                    {
                      child.Special = special1;
                    }
                  }

                  var filteredTimeRange = StatsUtil.FilterTimeRange(timeRange, startTime, stopTime);
                  stats.TotalSeconds = filteredTimeRange.GetTotal();
                  covered = filteredTimeRange;
                }
                else
                {
                  expandedStats.Add(stats);
                  covered = _activity.Apply(stats, owner, startTime, stopTime);
                }

                // Group View unions the same coverage used for this row's Sec and Busy.
                if (covered is not null) stats.Ranges = covered;
                BusyTimePolicy.Apply(stats, covered);

                _raidTotals.ResistCounts.TryGetValue(stats.Name, out var resists);
                StatsUtil.UpdateCalculations(stats, _raidTotals, resists);

                if (_raidTotals.Specials.TryGetValue(stats.OrigName, out var special2))
                {
                  stats.Special = special2;
                }
              }

              var playerClass = options.Scope is { } scope ? scope.ClassAt(stats.OrigName, lastTime)
                : PlayerRegistry.Instance.GetPlayerClass(stats.OrigName, lastTime);
              stats.ClassName = playerClass;
              playerClasses.TryAdd(stats.OrigName, playerClass);

              if (!string.IsNullOrEmpty(playerClass))
              {
                uniqueClasses.Add(playerClass);
              }
            }

            /*
             * A diagnostic split inside what used to be one "present" number: the loop above walks EVERY name on the board -
             * mobs included, 12k of them on a group night - copying each name's time ranges and asking the registry for a
             * class, while everything below is O(players) summary arithmetic. They scale differently, so they get separate
             * words ("totals" = per-name assembly, "present" = combined stats and events).
             */
            StatsBuildTrace.Stage(trace, "totals");

            var combined = new CombinedStats
            {
              RaidStats = _raidTotals,
              TargetTitle = StatsUtil.CombinedPrefix(_selected.Count, options.ShorthandCombinedCount) + _title,
              TimeTitle = string.Format(CultureInfo.CurrentCulture, StatsUtil.TimeFormat, _raidTotals.TotalSeconds),
              TotalTitle = string.Format(CultureInfo.CurrentCulture, StatsUtil.TotalFormat, StatsUtil.FormatTotals(_raidTotals.Total),
                " Damage ", StatsUtil.FormatTotals(_raidTotals.Dps)),
              PlayerClasses = playerClasses
            };

            combined.StatsList.AddRange(topLevelStats.Values);
            combined.StatsList.Sort(static (a, b) => b.Total.CompareTo(a.Total));
            combined.FullTitle = StatsUtil.FormatTitle(combined.TargetTitle, combined.TimeTitle, combined.TotalTitle);
            combined.ShortTitle = StatsUtil.FormatTitle(combined.TargetTitle, combined.TimeTitle);
            combined.ExpandedStatsList.AddRange(expandedStats);
            combined.ExpandedStatsList.Sort(static (a, b) => b.Total.CompareTo(a.Total));
            combined.UniqueClasses.AddRange(uniqueClasses);
            combined.UniqueClasses.Sort(StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < combined.ExpandedStatsList.Count; i++)
            {
              combined.ExpandedStatsList[i].Rank = Convert.ToUInt16(i + 1);
              if (combined.StatsList.Count > i)
              {
                var stats = combined.StatsList[i];
                stats.Rank = Convert.ToUInt16(i + 1);

                if (childrenStats.TryGetValue(stats.CreditRow, out var children))
                {
                  var sortedChildren = new List<PlayerStats>(children.Values);
                  sortedChildren.Sort(static (a, b) => b.Total.CompareTo(a.Total));
                  combined.Children.Add(stats.CreditRow, sortedChildren);
                }
              }
            }

            StatsBuildTrace.Stage(trace, "present");

            var genEvent = new StatsGenerationEvent
            {
              SessionId = _captureSessionId,
              Type = Labels.DamageParse,
              State = "COMPLETED",
              CombinedStats = combined,
              Limited = damageValidator.IsDamageLimited()
            };

            _chartFilter = damageValidator;
            genEvent.Groups.AddRange(_damageGroups);
            genEvent.UniqueGroupCount = _damageGroupIds.Count;
            EventsGenerationStatus?.Invoke(genEvent);
            // Everything from here down is arithmetic and lists over what survived the walk: O(names on the board), not
            // O(records). It is the half a "one row changed" refresh would run on its own.
            _lastStatsEvent = genEvent;
            FireChartEvent("UPDATE");
            // generating new stats
          }
          catch (Exception ex)
          {
            options.Stop.ThrowIfCancellationRequested();
            options.BuildFailed = true;
            Log.Error(ex);
            if (StatsBuildTrace.FailFast)
              throw;   // tests: a swallowed builder throw is an empty board, not a failed run
          }
        }
      }

      return;

    }

    private void FireNewStatsEvent()
    {
      EventsGenerationStatus?.Invoke(new StatsGenerationEvent
        { SessionId = _captureSessionId, Type = Labels.DamageParse, State = "STARTED" });
    }

    private void FireNoDataEvent(GenerateStatsOptions options, string state)
    {
      EventsGenerationStatus?.Invoke(new StatsGenerationEvent
        { SessionId = _captureSessionId, Type = Labels.DamageParse, State = state });
      FireChartEvent("CLEAR");
    }

    private void Reset()
    {
      _allDamageGroups = _damageGroups = [];
      // generating new stats
      _damageGroupIds.Clear();
      _chartFilter = null;
      _raidTotals = StatsUtil.CreatePlayerStats(Labels.RaidTotals);
      _credit = new DamageOwnerCredit();
      _activity.Clear();
      _selected = null;
      // nothing to do
      _title = "";
    }

    private void UpdatePetMapping(DamageRecord damage, double time)
    {
      var ownership = _credit.Observe(damage, time);
      _activity.Observe(damage.Attacker, ownership);
    }
  }
}

