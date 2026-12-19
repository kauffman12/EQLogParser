
using log4net;
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;

namespace EQLogParser
{
  internal class TankingStatsBuilder
  {
    private static readonly ILog Log = LogManager.GetLogger(MethodBase.GetCurrentMethod()?.DeclaringType);

    internal static TankingStatsBuilder Instance = new();
    internal event Action<DataPointEvent> EventsUpdateDataPoint;
    internal event Action<StatsGenerationEvent> EventsGenerationStatus;
    private readonly object _lock = new();
    private readonly Dictionary<int, byte> _tankingGroupIds = [];
    private readonly ConcurrentDictionary<string, TimeRange> _playerTimeRanges = new();
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, TimeRange>> _playerSubTimeRanges = new();
    private List<List<ActionGroup>> _allTankingGroups;
    private List<List<ActionGroup>> _tankingGroups = [];
    private PlayerStats _raidTotals;
    private List<Fight> _selected;
    private int _captureSessionId;
    private string _title;

    /*
     * Same law as DamageStatsBuilder: the clear signal belongs to the singleton, never to an instance. Tanking is the
     * half DerivedTotals builds a second time for every damage-meter refresh, so an instance subscription here leaked
     * twice per tick - see DamageStatsBuilder's static constructor for the measurement.
     */
    static TankingStatsBuilder()
    {
      Instance.ClearedByActiveData();
    }

    private void ClearedByActiveData() => CombatEvents.ActiveDataCleared += (_) => Reset();

    // Traced wrapper (see StatsBuildTrace): re-slicing the groups in hand, which is what this pane's own dials ask for.
    internal void RebuildTotalStats(GenerateStatsOptions options)
    {
      options.BuildFailed = false;
      var trace = StatsBuildTrace.Begin("tanking", options.Source, "re-slice", options.BuildGroup);
      try
      {
        RebuildTotalStatsCore(options, trace);
      }
      finally
      {
        StatsBuildTrace.End(trace, $"window {options.MinSeconds}..{options.MaxSeconds} type {options.DamageType}");
      }
    }

    private void RebuildTotalStatsCore(GenerateStatsOptions options, in StatsBuildTrace.Handle trace)
    {
      ChartDataGeneration = trace.Seq;

      lock (_lock)
      {
        if (_tankingGroups.Count > 0)
        {
          FireNewStatsEvent();
          ComputeTankingStats(options, trace);
        }
      }
    }

    // Traced wrapper (see StatsBuildTrace).
    internal void BuildTotalStats(GenerateStatsOptions options)
    {
      options.BuildFailed = false;
      var trace = StatsBuildTrace.Begin("tanking", options.Source, "full", options.BuildGroup);
      try
      {
        BuildTotalStatsCore(options, trace);
      }
      finally
      {
        StatsBuildTrace.End(trace, $"npcs={options.Npcs.Count} type {options.DamageType}");
      }
    }

    private void BuildTotalStatsCore(GenerateStatsOptions options, in StatsBuildTrace.Handle trace)
    {
      ChartDataGeneration = trace.Seq;
      lock (_lock)
      {
        try
        {
          _captureSessionId = options.SessionId;
          FireNewStatsEvent();
          Reset();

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

          // Phases named and timed the way DamageStatsBuilder's are (StatsBuildTrace.Stage): which half of a tanking
          // rebuild costs, separately from materialization.
          var damageBlocks = new List<ActionGroup>();
          foreach (var fight in CollectionsMarshal.AsSpan(_selected))
          {
            damageBlocks.AddRange(fight.TankingBlocks);

            if (fight.GroupId > -1)
            {
              _tankingGroupIds[fight.GroupId] = 1;
            }

            _raidTotals.Ranges.Add(new TimeSegment(fight.BeginTankingTime, fight.LastTankingTime));
            StatsUtil.UpdateRaidTimeRanges(fight.TankSegments, fight.TankSubSegments, _playerTimeRanges, _playerSubTimeRanges);
          }

          // Once for the whole selection instead of once per fight (the damage board carried the same line): merging is
          // idempotent, so adding the same spans again proved nothing and each proof cost a search - on a whole-capture
          // selection that is 4,452 searches through a growing list. Null-guarded for an empty selection, which carries
          // no AllRanges at all.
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
            for (var i = 0; i < damageBlocks.Count;)
            {
              var blockTime = damageBlocks[i].BeginTime;

              if (_raidTotals.Ranges.TimeSegments.Count > rangeIndex && blockTime > _raidTotals.Ranges.TimeSegments[rangeIndex].EndTime)
              {
                rangeIndex++;
                if (newBlock.Count > 0)
                {
                  _tankingGroups.Add(newBlock);
                }

                newBlock = [];
              }

              if (i + 1 < damageBlocks.Count && damageBlocks[i + 1].BeginTime == blockTime)
              {
                // Parallel fights: one entry per second is what the chart's buckets assume, so this run becomes a single
                // joined block. The only allocation left in this phase.
                var joined = new ActionGroup { BeginTime = blockTime };
                while (i < damageBlocks.Count && damageBlocks[i].BeginTime == blockTime)
                {
                  joined.Actions.AddRange(damageBlocks[i++].Actions);
                }

                newBlock.Add(joined);
              }
              else
              {
                // Grouped by REFERENCE, as on the damage board: these are `Fight.TankingBlocks`, already one ActionGroup
                // per second of that fight, and copying each one (a fresh list of record references per second of being
                // beaten on) measured as the whole cost of this phase - `groups 1068 ms` against `walk 30 ms` on a
                // whole-capture selection. Nothing mutates a finished group's Actions.
                newBlock.Add(damageBlocks[i++]);
              }
            }

            _tankingGroups.Add(newBlock);
            StatsBuildTrace.Stage(trace, "groups");
            ComputeTankingStats(options, trace);
          }
          else if (_selected == null || _selected.Count == 0)
          {
            FireNoDataEvent("NONPC", options.DamageType);
          }
          else
          {
            FireNoDataEvent("NODATA", options.DamageType);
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

    /*
     * B13: the content generation this builder's groups currently hold -- the trace sequence of the build that wrote them (-1 until a
     * build has run). Stamped on every chart event so a chart can tell "new data to aggregate" from "the same question again"; see
     * DataPointEvent.DataGeneration. A build ALWAYS restamps (that is what makes reuse safe), and this builder's groups are written only
     * inside builds -- the one exception clears them and resets this to -1 with them.
     */
    internal long ChartDataGeneration { get; private set; } = -1;

    internal void FireChartEvent(string action, int damageType, List<PlayerStats> selected = null, bool reset = false)
    {
      lock (_lock)
      {
        // this happens when summary window is hidden so reset any time interval
        if (reset)
        {
          _tankingGroups = _allTankingGroups ?? [];
        }

        // send update
        var de = new DataPointEvent { Action = action, DataGeneration = ChartDataGeneration, Iterator = new TankGroupCollection(_tankingGroups, damageType) };

        if (selected is not null)
        {
          de.Selected.AddRange(selected);
        }

        EventsUpdateDataPoint?.Invoke(de);
      }
    }

    private void ComputeTankingStats(GenerateStatsOptions options, in StatsBuildTrace.Handle trace)
    {
      lock (_lock)
      {
        var individualStats = new Dictionary<string, PlayerStats>();

        if (_raidTotals is not null)
        {
          // always start over
          _raidTotals.Total = 0;
          _raidTotals.MaxBeginTime = double.NaN;
          _raidTotals.MinBeginTime = double.NaN;
          var startTime = double.NaN;
          var stopTime = double.NaN;

          try
          {
            // dont do max/min check to raid totals like damage stats manager so changing damage type will work correctly
            if ((options.MaxSeconds > -1 && options.MaxSeconds < _raidTotals.MaxTime) || (options.MinSeconds > 0 && options.MinSeconds < _raidTotals.MaxTime))
            {
              StatsUtil.UpdateMinMaxTimes(_raidTotals, options, out startTime, out stopTime);

              var filteredGroups = new List<List<ActionGroup>>();
              foreach (var group in _allTankingGroups)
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
              }

              _tankingGroups = filteredGroups;
              _raidTotals.TotalSeconds = options.MaxSeconds - options.MinSeconds;
              _raidTotals.MinTime = options.MinSeconds;
            }
            else
            {
              _tankingGroups = _allTankingGroups;
              _raidTotals.MinTime = 0;
              _raidTotals.TotalSeconds = _raidTotals.MaxTime;
            }

            StatsBuildTrace.Stage(trace, "window");

            var lastTime = double.NaN;
            var prevPlayerTimes = new Dictionary<string, double>();
            foreach (var group in CollectionsMarshal.AsSpan(_tankingGroups))
            {
              var swings = new DamageSwingAccounting();
              foreach (var block in CollectionsMarshal.AsSpan(group))
              {
                options.Stop.ThrowIfCancellationRequested();
                foreach (var action in block.Actions)
                {
                  if (action is DamageRecord record)
                  {
                    if (options.DamageType == 0 || (options.DamageType == 1 && StatsUtil.IsMelee(record)) || (options.DamageType == 2 && !StatsUtil.IsMelee(record)))
                    {
                      _raidTotals.Total += record.Total;
                      var stats = StatsUtil.CreatePlayerStats(individualStats, record.Defender);
                      stats.CreditRow = DamageCreditId.Actor(record.Defender);
                      var isNewFrame = StatsUtil.CheckNewFrame(prevPlayerTimes, stats.Name, block.BeginTime);
                      var swing = swings.Observe(record, block.BeginTime);
                      StatsUtil.UpdateDamageStats(stats, record, isNewFrame, swing: swing, incoming: true);
                      BusyTimePolicy.Note(stats, block.BeginTime);
                      var subStats = stats.SubStatOf(record.SubType, record.Type);

                      var critHits = subStats.CritHits;
                      StatsUtil.UpdateDamageStats(subStats, record, false, swing: swing, incoming: true);

                      // don't count misses/dodges or where no damage was done; scoped builds keep no amounts (GenerateStatsOptions.CollectHitTotals).
                      if (record.Total > 0 && options.CollectHitTotals)
                      {
                        // The histogram is not built here: the walk keeps the amount and Attempt turns the list into counts when HitFreqChart asks.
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
            if (options.Scope is null) StatsUtil.PopulateSpecials(_raidTotals);

            var uniqueClasses = new HashSet<string>();
            var playerClasses = new Dictionary<string, string>();
            foreach (var stats in individualStats.Values)
            {
              // update before using _playerTimeRanges
              StatsUtil.UpdateAllStatsTimeRanges(stats, _playerTimeRanges, _playerSubTimeRanges, startTime, stopTime);
              StatsUtil.UpdateCalculations(stats, _raidTotals);

              if (_raidTotals.Specials.TryGetValue(stats.OrigName, out var special2))
              {
                stats.Special = special2;
              }

              var timeRange = new TimeRange();
              if (_playerTimeRanges.TryGetValue(stats.Name, out var range))
              {
                timeRange.Add(range.TimeSegments);
              }

              var filteredTimeRange = StatsUtil.FilterTimeRange(timeRange, startTime, stopTime);
              stats.TotalSeconds = filteredTimeRange.GetTotal();

              // Busy is cut inside the span this row's Sec was just read from, so incoming attempts cannot out-count their own range.
              BusyTimePolicy.Apply(stats, filteredTimeRange);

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
             * Same diagnostic split as DamageStatsBuilder: the loop above touches EVERY name on the board (mobs included),
             * copying each name's time ranges and asking the registry for a class, while what follows is O(players) summary
             * arithmetic. They scale differently - 12k names on a group night cost ~55 ms here as well.
             */
            StatsBuildTrace.Stage(trace, "totals");

            var combined = new CombinedStats
            {
              RaidStats = _raidTotals,
              TargetTitle = StatsUtil.CombinedPrefix(_selected.Count, options.ShorthandCombinedCount) + _title,
              TimeTitle = string.Format(CultureInfo.CurrentCulture, StatsUtil.TimeFormat, _raidTotals.TotalSeconds),
              TotalTitle = string.Format(CultureInfo.CurrentCulture, StatsUtil.TotalFormat, StatsUtil.FormatTotals(_raidTotals.Total),
                " Tanked ", StatsUtil.FormatTotals(_raidTotals.Dps)),
              PlayerClasses = playerClasses
            };

            combined.StatsList.AddRange(individualStats.Values);
            combined.StatsList.Sort(static (a, b) => b.Total.CompareTo(a.Total));
            combined.FullTitle = StatsUtil.FormatTitle(combined.TargetTitle, combined.TimeTitle, combined.TotalTitle);
            combined.ShortTitle = StatsUtil.FormatTitle(combined.TargetTitle, combined.TimeTitle);
            combined.UniqueClasses.AddRange(uniqueClasses);
            combined.UniqueClasses.Sort(StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < combined.StatsList.Count; i++)
            {
              combined.StatsList[i].Rank = Convert.ToUInt16(i + 1);
            }

            // generating new stats
            var genEvent = new StatsGenerationEvent
            {
              SessionId = _captureSessionId,
              Type = Labels.TankParse,
              State = "COMPLETED",
              CombinedStats = combined
            };

            genEvent.Groups.AddRange(_tankingGroups);
            genEvent.UniqueGroupCount = _tankingGroupIds.Count;
            EventsGenerationStatus?.Invoke(genEvent);
            FireChartEvent("UPDATE", options.DamageType);
            StatsBuildTrace.Stage(trace, "present");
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

    }

    private void FireNewStatsEvent()
    {
      // generating new stats
      EventsGenerationStatus?.Invoke(new StatsGenerationEvent
        { SessionId = _captureSessionId, Type = Labels.TankParse, State = "STARTED" });
    }

    private void FireNoDataEvent(string state, int damageType)
    {
      // nothing to do
      EventsGenerationStatus?.Invoke(new StatsGenerationEvent
        { SessionId = _captureSessionId, Type = Labels.TankParse, State = state });
      FireChartEvent("CLEAR", damageType);
    }

    private void Reset()
    {
      _allTankingGroups = _tankingGroups;
      _tankingGroups.Clear();
      _tankingGroupIds.Clear();
      _raidTotals = StatsUtil.CreatePlayerStats(Labels.RaidTotals);
      _playerTimeRanges.Clear();
      _playerSubTimeRanges.Clear();
      _selected = null;
      _title = "";
    }
  }
}
