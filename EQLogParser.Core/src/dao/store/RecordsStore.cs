using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace EQLogParser
{
  /* Process-lifetime singleton: its Timer is disposed by Shutdown() when LifecycleManager tears the app
   * down (and it is never re-created afterwards), so it is deliberately not IDisposable. */
  [SuppressMessage("Microsoft.Design", "CA1001:TypesThatOwnDisposableFieldsShouldBeDisposable",
    Justification = "Singleton owned by LifecycleManager; the event timer is disposed in Shutdown(). See class comment.")]
  internal class RecordsStore : ILifecycle
  {
    internal event Action<string> RecordsUpdatedEvent;
    private static readonly Lazy<RecordsStore> Lazy = new(() => new RecordsStore());
    internal static RecordsStore Instance => Lazy.Value; // instance
    // records
    public const string DeathRecords = "DeathRecords";
    // No heal lane: the capture's heal fact table is the record list (see HealRecordSource). Keeping a second copy
    // of every heal as live objects measured 766,713 HealRecord / 29.25 MB for two readers, one of which had already
    // moved to materialized spans.
    public const string LootRecords = "LootRecords";
    public const string LootRecordsToAssign = "LootRecordsToAssign";
    public const string MezBreakRecords = "MezBreakRecords";
    public const string RandomRecords = "RandomRecords";
    public const string SpellRecords = "SpellRecords";
    public const string ResistRecords = "ResistRecords";
    public const string SpecialRecords = "SpecialRecords";
    public const string ZoneRecords = "ZoneRecords";
    // stats
    private readonly ConcurrentDictionary<string, List<RecordList>> _recordDictionaries = new();
    private readonly ConcurrentDictionary<string, bool> _recordNeedsEvent = new();
    private readonly Dictionary<string, NpcResistStats> _npcSpellStatsDict = [];

    // Cast lookup runs during ingest, within eight log seconds before each landing. Keep a generous rolling horizon;
    // prune by time, not position, so out-of-order entries inside the horizon survive. Older pruned history is not replayable.
    // docs/DesignNotes.md → "Received spells use evidence local to their landing line".
    internal const double CastHistoryHorizonS = 120;

    private readonly List<RecordList> _playerAmbiguityCastCache = [];

    // Log time at which the next sweep runs: one per horizon, so the amortized cost per cast is a division.
    private double _nextCastPruneAtS = double.NaN;
    // One entry per ambiguous spell name. The value carries its own ordering fact — see CastHistory.
    private readonly ConcurrentDictionary<string, CastHistory> _spellNameIndex = new();

    private readonly Timer _eventTimer;

    private static readonly string[] TimedRecordTypes =
    [
      DeathRecords,
      LootRecords,
      LootRecordsToAssign,
      MezBreakRecords,
      RandomRecords,
      SpellRecords,
      ResistRecords,
      SpecialRecords,
      ZoneRecords
    ];

    private RecordsStore()
    {
      LifecycleManager.Register(this);

      // initialize dictionaries
      foreach (var type in TimedRecordTypes)
      {
        _recordDictionaries[type] = [];
      }

      _eventTimer = new Timer(SendEvents, null, TimeSpan.FromMilliseconds(1500), TimeSpan.FromMilliseconds(1500));
    }

    internal void Add(DeathRecord record, double beginTime) => Add(DeathRecords, record, beginTime);
    internal void Add(MezBreakRecord record, double beginTime) => Add(MezBreakRecords, record, beginTime);
    internal void Add(RandomRecord record, double beginTime) => Add(RandomRecords, record, beginTime);
    internal void Add(ResistRecord record, double beginTime) => Add(ResistRecords, record, beginTime);
    internal void Add(ReceivedSpell spell, double beginTime) => AddSpellRecord(spell, beginTime);
    internal void Add(SpecialRecord record, double beginTime) => Add(SpecialRecords, record, beginTime);
    internal void Add(ZoneRecord record, double beginTime) => Add(ZoneRecords, record, beginTime);
    internal IEnumerable<(double, DeathRecord)> GetAllDeaths() => GetAll(DeathRecords).Select(r => (r.Item1, (DeathRecord)r.Item2));
    internal IEnumerable<(double, LootRecord)> GetAllLoot() => GetAll(LootRecords).Select(r => (r.Item1, (LootRecord)r.Item2));
    internal IEnumerable<(double, MezBreakRecord)> GetAllMezBreaks() => GetAll(MezBreakRecords).Select(r => (r.Item1, (MezBreakRecord)r.Item2));
    internal IEnumerable<(double, RandomRecord)> GetAllRandoms() => GetAll(RandomRecords).Select(r => (r.Item1, (RandomRecord)r.Item2));
    internal IEnumerable<(double, ResistRecord)> GetAllResists() => GetAll(ResistRecords).Select(r => (r.Item1, (ResistRecord)r.Item2));
    internal IEnumerable<(double, SpecialRecord)> GetAllSpecials() => GetAll(SpecialRecords).Select(r => (r.Item1, (SpecialRecord)r.Item2));
    internal IEnumerable<(double, ZoneRecord)> GetAllZoning() => GetAll(ZoneRecords).Select(r => (r.Item1, (ZoneRecord)r.Item2));
    internal IEnumerable<(double, DeathRecord)> GetDeathsDuring(double beginTime, double endTime) =>
      GetDuring(DeathRecords, beginTime, endTime).Select(r => (r.Item1, (DeathRecord)r.Item2));
    internal IEnumerable<(double, SpecialRecord)> GetSpecialsDuring(double beginTime, double endTime) =>
      GetDuring(SpecialRecords, beginTime, endTime).Select(r => (r.Item1, (SpecialRecord)r.Item2));
    internal IEnumerable<(double, IAction)> GetSpellsDuring(double beginTime, double endTime, bool reverse = false) =>
      GetDuring(SpellRecords, beginTime, endTime, reverse).Select(r => (r.Item1, (IAction)r.Item2));

    // Spell appends and interruptions share this lock with an export's bounded copy, including same-second appends.
    internal void VisitSpellSnapshot(List<TimeSegment> windows, Action<double, IAction> copy)
    {
      var list = _recordDictionaries[SpellRecords];
      lock (list)
      {
        foreach (var window in windows)
        {
          foreach (var group in WindowOf(list, window.BeginTime, window.EndTime, reverse: false))
          {
            foreach (var record in group.Records) copy(group.BeginTime, (IAction)record);
          }
        }
      }
    }

    internal void MarkInterrupted(SpellCast cast)
    {
      lock (_recordDictionaries[SpellRecords]) cast.Interrupted = true;
    }

    public void Shutdown()
    {
      _eventTimer?.Dispose();
      Clear();
    }

    public void Clear(bool serverChanged = true)
    {
      foreach (var type in TimedRecordTypes)
      {
        var list = _recordDictionaries[type];
        lock (list) list.Clear();
      }

      _recordNeedsEvent.Clear();

      lock (_playerAmbiguityCastCache)
      {
        _playerAmbiguityCastCache.Clear();
      }

      foreach (var history in _spellNameIndex.Values)
      {
        lock (history)
        {
          history.Casts.Clear();

          // A cleared history is ordered again by definition, and the flag is per session: the next log's appends
          // start from nothing, so carrying a retired fast path across captures would cost queries for no safety.
          history.AscendingTime = true;
        }
      }
      _spellNameIndex.Clear();

      // A new capture starts the horizon over: the first cast of the next session schedules the first sweep.
      _nextCastPruneAtS = double.NaN;

      lock (_npcSpellStatsDict)
      {
        _npcSpellStatsDict.Clear();
      }

    }

    internal void Add(LootRecord record, double beginTime)
    {
      Add(LootRecords, record, beginTime);
      if (record.IsCurrency) return;

      // if quantity zero then loot needs to be assigned
      if (record.Quantity == 0)
      {
        Add(LootRecordsToAssign, record, beginTime);
        return;
      }

      // loot assigned so remove previous instance
      if (_recordDictionaries.TryGetValue(LootRecordsToAssign, out var toAssign) && toAssign.Count > 0)
      {
        lock (toAssign)
        {
          // remove old records first
          toAssign.RemoveAll(r => (beginTime - r.BeginTime) > 1800);

          var toAssignCopy = toAssign.ToArray();
          for (var i = toAssignCopy.Length - 1; i >= 0; i--)
          {
            FindItem(i, toAssign, toAssignCopy, LootedQuery);
            FindItem(i, toAssign, toAssignCopy, LeftQuery);
          }
        }
      }

      void FindItem(int i, List<RecordList> toAssign, RecordList[] toAssignCopy, Func<LootRecord, bool> query)
      {
        var recordsCopy = toAssignCopy[i].Records.ToArray();
        if (recordsCopy.Cast<LootRecord>().FirstOrDefault(query) is { } found)
        {
          Remove(toAssign, toAssignCopy[i], found);
          if (_recordDictionaries.TryGetValue(LootRecords, out var looted) && looted.FirstOrDefault(r => r.BeginTime.Equals(toAssignCopy[i].BeginTime)) is { } orig)
          {
            lock (looted)
            {
              if (orig.Records.Cast<LootRecord>().FirstOrDefault(query) is { } found2)
              {
                Remove(looted, orig, found2);
              }
            }
          }
        }
      }

      bool LootedQuery(LootRecord r) => (r.Npc?.StartsWith("Given (", StringComparison.OrdinalIgnoreCase) == true || r.Npc?.StartsWith("Won Roll", StringComparison.OrdinalIgnoreCase) == true) &&
        r.Player == record.Player && r.Item == record.Item;
      bool LeftQuery(LootRecord r) => r.Npc?.EndsWith("(Left on Chest)", StringComparison.OrdinalIgnoreCase) == true &&
        r.Item == record.Item && r.Npc?.StartsWith(record.Npc, StringComparison.OrdinalIgnoreCase) == true;
    }

    internal void Add(SpellCast spell, double beginTime)
    {
      AddSpellRecord(spell, beginTime);
      if (spell.SpellData?.HasAmbiguity != true)
      {
        return;
      }

      lock (_playerAmbiguityCastCache)
      {
        Add(_playerAmbiguityCastCache, spell, beginTime);
        if (string.IsNullOrEmpty(spell.Spell)) return;
        var cached = new CachedCast(beginTime, spell);
        var history = _spellNameIndex.GetOrAdd(spell.Spell, _ => new CastHistory());
        lock (history)
        {
          history.Add(cached);
        }

        PruneCastHistoryLocked(beginTime);
      }
    }

    internal IEnumerable<NpcResistStats> GetAllNpcResistStats()
    {
      NpcResistStats[] statsCopy;
      lock (_npcSpellStatsDict)
      {
        statsCopy = _npcSpellStatsDict.Values.ToArray();
      }

      foreach (var stat in statsCopy)
      {
        yield return stat;
      }
    }

    internal List<CachedCast> GetCastsBySpellName(string spellName, double duration, double beginTime)
    {
      if (!_spellNameIndex.TryGetValue(spellName, out var history))
      {
        return [];
      }

      // Match Add/prune's lock order: cache → history. A query must not walk slots while a sweep clears them.
      lock (_playerAmbiguityCastCache)
      {
        var oldestTime = beginTime - duration;
        lock (history)
        {
          var casts = history.Casts;
          // Plain null, no `?`: Core compiles with nullable annotations disabled, and annotating anyway is the
          // CS8632 this repo has had nine of — the fix is the annotation context or none at all, never a pragma.
          List<CachedCast> result = null;
          for (var i = casts.Count - 1; i >= 0; i--)
          {
            var cast = casts[i];
            if (cast.BeginTime >= oldestTime)
            {
              if (cast.BeginTime <= beginTime)
              {
                result ??= [];
                result.Add(cast);
              }
            }
            else if (history.AscendingTime)
            {
              // Ascending appends, so everything further back is at least as old as this entry.
              break;
            }
          }

          return result ?? [];
        }
      }
    }

    /*
     * Drop what no question can reach anymore. Runs under the caller's lock on the add path, once per horizon of LOG time (not
     * once per cast), and touches only these two caches — SpellRecords keeps its full session list because a buff column may ask
     * for any window of the night through GetSpellsDuring.
     */
    private void PruneCastHistoryLocked(double newestS)
    {
      if (!double.IsNaN(_nextCastPruneAtS) && newestS < _nextCastPruneAtS)
      {
        return;
      }

      // Sweep every quarter-horizon so what is retained stays close to one horizon; a sweep costs a division per cast in between.
      _nextCastPruneAtS = newestS + CastHistoryHorizonS / 4;
      var cutoff = newestS - CastHistoryHorizonS;

      lock (_playerAmbiguityCastCache)
      {
        var keep = 0;
        for (var i = 0; i < _playerAmbiguityCastCache.Count; i++)
        {
          if (_playerAmbiguityCastCache[i].BeginTime >= cutoff)
          {
            if (keep != i) _playerAmbiguityCastCache[keep] = _playerAmbiguityCastCache[i];
            keep++;
          }
        }

        if (keep < _playerAmbiguityCastCache.Count) _playerAmbiguityCastCache.RemoveRange(keep, _playerAmbiguityCastCache.Count - keep);
      }

      /*
       * Order-preserving compaction per name: keep every entry at or after the cutoff, in arrival order. Deliberately NOT
       * "RemoveRange from the front while the front is old" — these lists come from a text log and CastHistory.AscendingTime exists
       * precisely because appends are not guaranteed ascending, so a recent entry can be parked anywhere in the list. A front-only
       * sweep there is the one mistake that changes WHICH rank an abbreviation resolves to, and the board would look fine anyway.
       */
      foreach (var history in _spellNameIndex.Values)
      {
        lock (history)
        {
          var casts = history.Casts;
          var keep = 0;
          for (var i = 0; i < casts.Count; i++)
          {
            if (casts[i].BeginTime >= cutoff)
            {
              if (keep != i) casts[keep] = casts[i];
              keep++;
            }
          }

          if (keep < casts.Count) casts.RemoveRange(keep, casts.Count - keep);
        }
      }
    }

    internal void UpdateNpcSpellStats(string npc, SpellResist resist, bool isResist = false)
    {
      if (!string.IsNullOrEmpty(npc))
      {
        NpcResistStats npcStats;
        npc = npc.ToLower(null);

        lock (_npcSpellStatsDict)
        {
          if (!_npcSpellStatsDict.TryGetValue(npc, out npcStats))
          {
            npcStats = new NpcResistStats { Npc = npc };
            _npcSpellStatsDict[npc] = npcStats;
          }
        }

        lock (npcStats)
        {
          if (!npcStats.ByResist.TryGetValue(resist, out var count))
          {
            count = new ResistCount();
            npcStats.ByResist[resist] = count;
          }

          if (isResist)
          {
            count.Resisted++;
          }
          else
          {
            count.Landed++;
          }
        }
      }
    }

    private void AddSpellRecord(IAction record, double beginTime)
    {
      var list = _recordDictionaries[SpellRecords];
      lock (list) Add(list, record, beginTime);
      _recordNeedsEvent[SpellRecords] = true;
    }

    private void Add(string type, IAction record, double beginTime)
    {
      if (!_recordDictionaries.TryGetValue(type, out var list))
      {
        return;
      }

      Add(list, record, beginTime);
      _recordNeedsEvent[type] = true;
    }

    private static void Add(List<RecordList> list, object record, double beginTime)
    {
      RecordList found;
      lock (list)
      {
        if (list.Count == 0)
        {
          var newRecordList = new RecordList { BeginTime = beginTime, Records = [record] };
          list.Add(newRecordList);
          return;
        }

        var end = list.Count - 1;
        if (list[end].BeginTime.Equals(beginTime))
        {
          found = list[end];
        }
        else
        {
          if (list[end].BeginTime < beginTime)
          {
            var newRecordList = new RecordList { BeginTime = beginTime, Records = [record] };
            list.Add(newRecordList);
            return;
          }

          // this shouldn't be needed in the current implementation
          if (CollectionUtil.BinarySearch(list, item => item.BeginTime.CompareTo(beginTime)) is var index)
          {
            if (index > -1)
            {
              found = list[index];
            }
            else
            {
              var newRecordList = new RecordList { BeginTime = beginTime, Records = [record] };
              list.Insert(~index, newRecordList);
              return;
            }
          }
        }
      }

      lock (found)
      {
        found.Records.Add(record);
      }
    }

    private IEnumerable<(double, object)> GetAll(string type)
    {
      if (_recordDictionaries.TryGetValue(type, out var list))
      {
        RecordList[] listCopy;
        lock (list)
        {
          listCopy = [.. list];
        }

        foreach (var group in listCopy)
        {
          object[] recordsCopy;
          lock (group.Records)
          {
            recordsCopy = [.. group.Records];
          }

          foreach (var record in recordsCopy)
          {
            yield return (group.BeginTime, record);
          }
        }
      }
    }

    /*
     * The window is LOCATED inside the list lock and only its own groups are copied out. This used to copy every group of
     * the night and then binary-search the copy, so a question about five minutes of a raid paid for all of it — the whole
     * capture's spell history copies 4.6 MB per call on a real log, and any narrower window was throwing that copy away.
     * Forward reads keep append order within a second. Reverse reads reverse both the seconds and the records inside them.
     */
    private IEnumerable<(double, object)> GetDuring(string type, double beginTime, double endTime, bool reverse = false)
    {
      if (_recordDictionaries.TryGetValue(type, out var list))
      {
        RecordList[] window;
        lock (list)
        {
          window = WindowOf(list, beginTime, endTime, reverse);
        }

        foreach (var group in window)
        {
          foreach (var record in ProcessRecordList(group, reverse))
          {
            yield return record;
          }
        }
      }
    }

    /// <summary>The groups whose time falls in [beginTime, endTime], in the direction the reader will walk them.</summary>
    private static RecordList[] WindowOf(List<RecordList> list, double beginTime, double endTime, bool reverse)
    {
      if (list.Count == 0 || beginTime > endTime) return [];

      var lo = CollectionUtil.BinarySearch(list, item => item.BeginTime.CompareTo(beginTime));
      if (lo < 0) lo = ~lo; // the first group at or after `beginTime`

      var hi = CollectionUtil.BinarySearch(list, item => item.BeginTime.CompareTo(endTime));
      if (hi < 0) hi = ~hi - 1; // the last group at or before `endTime`

      if (lo > hi || lo >= list.Count) return [];
      hi = Math.Min(hi, list.Count - 1);

      var window = new RecordList[hi - lo + 1];
      for (var i = 0; i < window.Length; i++) window[i] = list[lo + i];
      if (reverse) Array.Reverse(window);
      return window;
    }

    private static IEnumerable<(double, object)> ProcessRecordList(RecordList recordList, bool reverse)
    {
      object[] recordsCopy;
      lock (recordList)
      {
        recordsCopy = [.. recordList.Records];
      }

      if (reverse) Array.Reverse(recordsCopy);
      foreach (var record in recordsCopy)
      {
        yield return (recordList.BeginTime, record);
      }
    }


    /*
     * A System.Threading.Timer callback, so this runs on a thread-pool thread with no unhandled-exception net under it — an escaping
     * fault ends the process rather than costing one refresh. It also fans out to whoever happens to have a records window open, and those
     * handlers are not this class's business to trust: each one is therefore called on its own, so a subscriber that throws loses its own
     * refresh (named once, counted after that) without stopping the other windows or taking the application with it.
     */
    private void SendEvents(object state)
    {
      ThreadBoundary.Guard("records store event timer", () =>
      {
        var keys = _recordNeedsEvent.Keys.ToArray();
        _recordNeedsEvent.Clear();

        if (RecordsUpdatedEvent is null) return;
        var subscribers = RecordsUpdatedEvent.GetInvocationList();
        foreach (var key in keys)
        {
          foreach (var subscriber in subscribers)
          {
            var notify = (Action<string>)subscriber;
            ThreadBoundary.Guard($"records-updated subscriber {subscriber.Method.Name}", () => notify(key));
          }
        }
      });
    }

    private static void Remove(ICollection<RecordList> list, RecordList group, object item)
    {
      group.Records.Remove(item);
      if (group.Records.Count == 0)
      {
        list.Remove(group);
      }
    }



    private class RecordList
    {
      public double BeginTime { get; init; }
      public List<object> Records { get; init; }
    }

    internal readonly struct CachedCast
    {
      public readonly double BeginTime;
      public readonly SpellCast Cast;
      internal CachedCast(double beginTime, SpellCast cast) { BeginTime = beginTime; Cast = cast; }
    }

    /*
     * One ambiguous spell's cast history, plus the ONE fact about that history which lets a recent-cast query stop
     * early: whether every append landed at or after its predecessor. Tracked rather than assumed because the input
     * is a text log — timestamps can repeat, and a restored or concatenated file can hand the parser seconds out of
     * order. Three measured captures showed no violation, and a production path may not be built on that: one
     * backwards append flips this flag for good (within a session) and the caller goes back to walking the whole
     * list, which is exactly what it did before the bound existed. Losing the fast path is cheap; losing matches is
     * not, and an assumption here would lose them silently — same-looking board, wrong spell resolved.
     *
     * Equal timestamps keep the flag set: the window test is inclusive (>= endTime), so a run of casts inside one
     * second is still ascending for the purpose of "everything further back is older".
     */
    private sealed class CastHistory
    {
      internal readonly List<CachedCast> Casts = [];

      internal bool AscendingTime = true;

      internal void Add(CachedCast cast)
      {
        if (AscendingTime && Casts.Count > 0 && cast.BeginTime < Casts[^1].BeginTime)
        {
          AscendingTime = false;
        }

        Casts.Add(cast);
      }
    }
  }
}
