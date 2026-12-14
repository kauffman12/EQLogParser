using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace EQLogParser
{
  internal static class StatsUtil
  {
    internal static readonly CompositeFormat TimeFormat = CompositeFormat.Parse("in {0}s");
    internal static readonly CompositeFormat TotalFormat = CompositeFormat.Parse("{0}{1}@{2}");
    internal static readonly CompositeFormat TotalOnlyFormat = CompositeFormat.Parse("{0}");
    internal static readonly CompositeFormat PlayerFormat = CompositeFormat.Parse("{0} = ");
    internal static readonly CompositeFormat PlayerRankFormat = CompositeFormat.Parse("{0}. {1} = ");
    internal static readonly CompositeFormat SpecialFormat = CompositeFormat.Parse("{0} {{{1}}}");
    internal const int SpecialOffset = 15;
    internal const int DeathOffset = 15;

    private static readonly ConcurrentDictionary<string, byte> RegularMeleeTypes = new(new Dictionary<string, byte>
    {
      { "Bites", 1 }, { "Claws", 1 }, { "Crushes", 1 }, { "Pierces", 1 }, { "Punches", 1 }, { "Slashes", 1 }
    });

    internal static bool IsMelee(DamageRecord record)
    {
      return record.Type is Labels.Melee or Labels.Miss or Labels.Parry or Labels.Dodge or Labels.Block or Labels.Invulnerable or Labels.Riposte or Labels.Absorb;
    }

    internal static bool CheckNewFrame<T>(Dictionary<T, double> prevPlayerTimes, T name, double beginTime) where T : notnull
    {
      if (!prevPlayerTimes.TryGetValue(name, out var prevTime))
      {
        prevPlayerTimes[name] = beginTime;
        prevTime = beginTime;
      }

      var newFrame = beginTime > prevTime;

      if (newFrame)
      {
        prevPlayerTimes[name] = beginTime;
      }

      return newFrame;
    }

    internal static PlayerStats CreatePlayerStats(Dictionary<string, PlayerStats> individualStats, string key, string origName = null)
    {
      PlayerStats stats;
      lock (individualStats)
      {
        if (!individualStats.TryGetValue(key, out var value))
        {
          stats = CreatePlayerStats(key, origName);
          individualStats[key] = stats;
        }
        else
        {
          stats = value;
        }
      }

      return stats;
    }

    internal static PlayerStats CreatePlayerStats(string name, string origName = null)
    {
      origName ??= name;

      return new PlayerStats
      {
        Name = StringCache.GetOrAdd(name),
        OrigName = StringCache.GetOrAdd(origName),
        Percent = 100, // until something says otherwise
      };
    }

    /*
     * Find (or create) one row of a player's per-spell breakdown, in O(1).
     *
     * This used to `lock` the list and SCAN it with a string compare per entry, on EVERY record: a raider with 60 spell keys
     * paid up to 60 comparisons per swing, which is where a large slice of the damage board's walk lived. The map that
     * replaces the scan lives beside the list it indexes and is an ACCELERATOR only — the published order stays the list's,
     * and nothing adds to these lists except through here (grep `.SubStats.Add`), so one insert per key is all a map ever
     * sees. Callers reach it through PlayerStats.SubStatOf / SubStat2Of and PlayerSubStats.SubSubStatOf, which is what keeps
     * a list from being paired with another list's map.
     *
     * Keyed by `CreateRecordKey`, i.e. exactly what the scan compared: NOT by the (type, subType) pair, tempting as that is.
     * Two pairs can fold to one key — every non-DD/DoT type returns the subtype unchanged, so ("Spell", "Foo") and
     * ("Melee", "Foo") are the SAME row today — and a board whose sub-stat rows split differently is a different report.
     * The price kept is the one concatenation DD/DoT rows need; the price dropped is the scan.
     */
    internal static PlayerSubStats SubStatLookup(ref SubStatIndex index, ICollection<PlayerSubStats> individualStats, string subType, string type)
    {
      lock (individualStats)
      {
        index ??= new SubStatIndex();

        /*
         * The pair the caller already holds is tried first, so a repeat sighting never pays for the key string. This is not a second
         * rule about which row a record belongs to: entries land here only as the result of the key lookup below, so folding pairs
         * (("Melee","Foo") and ("Spell","Foo") are one row today) happens exactly where it always did.
         */
        var pair = (type, subType);
        if (index.ByPair is not null && index.ByPair.TryGetValue(pair, out var fast)) return fast;

        var key = CreateRecordKey(type, subType);

        PlayerSubStats row;
        if (key is null)
        {
          row = index.NoName ??= NewRow(individualStats, subType, type, key);
        }
        else if (!index.ByKey.TryGetValue(key, out row))
        {
          row = NewRow(individualStats, subType, type, key);
          index.ByKey[key] = row;
        }

        (index.ByPair ??= [])[(type, subType)] = row;
        return row;
      }
    }

    private static PlayerSubStats NewRow(ICollection<PlayerSubStats> individualStats, string subType, string type, string key)
    {
      var stats = new PlayerSubStats { ClassName = "", Name = StringCache.GetOrAdd(subType), Type = StringCache.GetOrAdd(type), Key = key };
      individualStats.Add(stats);
      return stats;
    }

    internal static string CreateRecordKey(string type, string subType)
    {
      var key = subType;

      if (type is Labels.Dd or Labels.Dot)
      {
        key = type + "=" + key;
      }

      return key;
    }

    /*
     * The prefix a board puts in front of the fight name when its numbers cover more than one encounter. Two surfaces read the
     * result and they do not have the same room: a summary pane has a title line to itself and spells the word out, while the
     * damage meter's title bar shares its row with the total, DPS and seconds and asks for the shorthand
     * (GenerateStatsOptions.ShorthandCombinedCount). The words live here because all three builders need them; which one a
     * surface gets is asked at its own door, never guessed from the count.
     */
    internal static string CombinedPrefix(int fightCount, bool shorthand)
      => fightCount > 1 ? (shorthand ? "C(" : "Combined (") + fightCount + "): " : "";

    internal static string FormatTitle(string targetTitle, string timeTitle, string damageTitle = "")
    {
      var result = targetTitle;
      if (!string.IsNullOrEmpty(timeTitle))
      {
        result += " " + timeTitle;
      }

      if (!string.IsNullOrEmpty(damageTitle))
      {
        result += ", " + damageTitle;
      }
      return result;
    }

    internal static string FormatTotals(long total, int roundTo = 2)
    {
      string result;

      if (total < 1000)
      {
        result = total.ToString(CultureInfo.CurrentCulture);
      }
      else if (total < 1000000)
      {
        result = $"{Math.Round((decimal)total / 1000, roundTo)}K";
      }
      else if (total < 1000000000)
      {
        result = $"{Math.Round((decimal)total / 1000 / 1000, roundTo)}M";
      }
      else
      {
        result = $"{Math.Round((decimal)total / 1000 / 1000 / 1000, roundTo)}B";
      }

      return result;
    }

    /*
     * A rate over an elapsed DURATION: a total divided by the seconds that produced it, rounded before it is stored as whole damage per
     * second. Encounter DPS on every board, each builder's raid line, the meter's own raid cell and a chart series' aggregate all divide
     * here, so a DPS cell and its raid total cannot disagree about one formula. A caller whose seconds can be zero asks first (a cast of
     * an infinity is not a rate), as ChartSeriesBuilder.SetRates does. A fixed whole-second window takes RateOverWholeSeconds instead.
     */
    internal static long RatePerSecond(long total, double seconds) => (long)Math.Round(total / seconds, 2);

    /*
     * A rate over a WHOLE-NUMBER window — the six logged seconds behind meter RDPS and the charts' rolling lane — divides as integers,
     * deliberately. Such a sum can sit past 2^53, where a double holds not every integer and rounding through one would drop units the
     * amounts themselves still carry (ChartRollingSeriesTest.WideAmountsAreNeverRoundedThroughFloatingPoint).
     * Truncation is part of that law rather than an oversight: the quotient stays
     * exact, and a window holding less than one damage per logged second prints 0, which is what the RDPS section of DesignNotes requires.
     * Nothing writes `/ 6` in place.
     */
    internal static long RateOverWholeSeconds(long total, int seconds) => total / seconds;

    internal static void UpdateMinMaxTimes(PlayerStats raidTotals, GenerateStatsOptions options, out double startTime, out double stopTime)
    {
      startTime = double.NaN;
      stopTime = double.NaN;

      var removeFromEnd = raidTotals.MaxTime - options.MaxSeconds;
      if (removeFromEnd > 0)
      {
        var reverse = raidTotals.Ranges.TimeSegments.ToList();
        reverse.Reverse();
        foreach (var range in reverse)
        {
          if (range.Total >= removeFromEnd)
          {
            stopTime = range.EndTime - removeFromEnd;
            raidTotals.MaxBeginTime = stopTime;
            break;
          }

          removeFromEnd -= range.Total;
        }
      }

      var removeFromStart = (double)options.MinSeconds;
      if (removeFromStart > 0)
      {
        foreach (var range in raidTotals.Ranges.TimeSegments)
        {
          if (range.Total >= removeFromStart)
          {
            startTime = range.BeginTime + removeFromStart;
            raidTotals.MinBeginTime = startTime;
            break;
          }

          removeFromStart -= range.Total;
        }
      }

      /*
       * This walk spends span lengths to buy "the last N seconds", and a span's length now includes the short silences Add welds into it. So N means what
       * TotalSeconds means rather than N raw seconds of activity, which is the one visible consequence of moving the tick rule (docs/DesignNotes.md ->
       * "TimeRange: the tick rule lives in Add"). Nothing is logged about it: a Debug line here could only be read by a build someone had already
       * reconfigured, and the behaviour it was checking is pinned by MergedTimeRangesTest instead.
       */
    }

    internal static void UpdateRaidTimeRanges(Dictionary<string, TimeSegment> segments, Dictionary<string, Dictionary<string, TimeSegment>> subSegments,
    ConcurrentDictionary<string, TimeRange> playerTimeRanges, ConcurrentDictionary<string, ConcurrentDictionary<string, TimeRange>> playerSubTimeRanges)
    {
      foreach (var entry in segments)
      {
        AddTimeEntry(playerTimeRanges, entry);
      }

      foreach (var subEntry in subSegments)
      {
        AddSubTimeEntry(playerSubTimeRanges, subEntry);
      }
    }

    internal static void AddSubTimeEntry(ConcurrentDictionary<string, ConcurrentDictionary<string, TimeRange>> playerSubTimeRanges,
      KeyValuePair<string, Dictionary<string, TimeSegment>> subEntry)
    {
      if (!playerSubTimeRanges.TryGetValue(subEntry.Key, out var ranges))
      {
        ranges = new ConcurrentDictionary<string, TimeRange>();
        playerSubTimeRanges[subEntry.Key] = ranges;
      }

      foreach (var typeEntry in subEntry.Value)
      {
        AddTimeEntry(ranges, typeEntry);
      }
    }

    /* Returns the span TotalSeconds was read out of (null when this name has none), so a reader that needs the same coverage - BusyTimePolicy -
       can cut against it instead of building a second one. */
    internal static TimeRange UpdateAllStatsTimeRanges(PlayerStats stats, ConcurrentDictionary<string, TimeRange> playerTimeRanges,
      ConcurrentDictionary<string, ConcurrentDictionary<string, TimeRange>> playerSubTimeRanges, double minTime = double.NaN, double maxTime = double.NaN)
    {
      TimeRange covered = null;

      if (playerTimeRanges.TryGetValue(stats.Name, out var range))
      {
        covered = FilterTimeRange(range, minTime, maxTime);
        stats.TotalSeconds = covered.GetTotal();
      }

      UpdateSubStatsTimeRanges(stats, playerSubTimeRanges, minTime, maxTime);

      return covered;
    }

    internal static void UpdateSubStatsTimeRanges(PlayerStats stats, ConcurrentDictionary<string, ConcurrentDictionary<string, TimeRange>> playerSubTimeRanges,
      double minTime = double.NaN, double maxTime = double.NaN)
    {
      if (playerSubTimeRanges.TryGetValue(stats.Name, out var subRanges))
      {
        UpdateSubStat(stats.SubStats, subRanges, minTime, maxTime);
        UpdateSubStat(stats.SubStats2, subRanges, minTime, maxTime);
      }
    }

    internal static void UpdateSubStat(List<PlayerSubStats> subStats, ConcurrentDictionary<string, TimeRange> subRanges, double minTime, double maxTime)
    {
      foreach (var subStat in CollectionsMarshal.AsSpan(subStats))
      {
        if (subRanges.TryGetValue(subStat.Key, out var subRange))
        {
          var filteredRange = FilterTimeRange(subRange, minTime, maxTime);
          subStat.TotalSeconds = filteredRange.GetTotal();
        }
      }
    }

    internal static void UpdateTimeSegments(Dictionary<string, TimeSegment> segments, Dictionary<string, Dictionary<string, TimeSegment>> subSegments,
      string key, string player, double time)
    {
      if (segments != null)
      {
        if (segments.TryGetValue(player, out var segment))
        {
          segment.EndTime = time;
        }
        else
        {
          segments[player] = new TimeSegment(time, time);
        }
      }

      if (!subSegments.TryGetValue(player, out var typeSegments))
      {
        typeSegments = [];
        subSegments[player] = typeSegments;
      }

      if (typeSegments.TryGetValue(key, out var typeSegment))
      {
        typeSegment.EndTime = time;
      }
      else
      {
        typeSegments[key] = new TimeSegment(time, time);
      }
    }

    /*
     * Count one damage event.
     *
     * Damage and healing shared this routine through their common base, which cost both of them a field they
     * cannot use and a switch they cannot land on: the labels below are damage vocabulary (Absorb, Parry,
     * Bane), the melee and bow counters mean nothing to a heal, and OverTotal sat in every damage record for
     * the pair. Splitting them is what lets HitRecord hold only what both kinds write; the heal half is
     * UpdateHealStats.
     */
    internal static bool CountsAsDamageHit(string type) => type is not (Labels.Absorb or Labels.DamageAbsorb
      or Labels.Block or Labels.Dodge or Labels.Miss or Labels.Parry or Labels.Riposte or Labels.Invulnerable);

    // Only melee outcomes open swings; a damage-absorption notification establishes no new attempt.
    internal static bool IsDefensiveOutcome(string type) => type is Labels.Absorb or Labels.Block or Labels.Dodge
      or Labels.Miss or Labels.Parry or Labels.Riposte or Labels.Invulnerable;

    internal static void UpdateDamageStats(PlayerSubStats stats, DamageRecord record, bool newFrame = false,
      bool isPet = false, DamageSwingCredit swing = default, bool incoming = false)
    {
      var newMeleeHit = false;
      var parseModifiers = true;

      switch (record.Type)
      {
        case Labels.DamageAbsorb:
          stats.DamageAbsorbs++;
          parseModifiers = false;
          break;
        case Labels.Absorb:
          stats.Absorbs++;
          if (!swing.AttemptCountedEarlier) stats.MeleeAttempts++;
          if (swing.AttemptCountedEarlier && swing.AccuracyExclusionCountedEarlier) stats.AbsorbExclusionOverlaps++;
          // A rune stops damage, not the connection. Only its unspent Strikethrough scores, never hit/crit modifiers.
          var unspent = LineModifiersParser.Unspent(record.ModifiersMask, swing.ModifiersCountedEarlier);
          if (LineModifiersParser.IsStrikethrough(unspent)) stats.StrikethroughHits++;
          parseModifiers = false;
          break;
        case Labels.Bane:
          stats.BaneHits++;
          break;
        case Labels.Block:
          stats.Blocks++;
          stats.MeleeAttempts++;
          break;
        case Labels.Dodge:
          stats.Dodges++;
          stats.MeleeAttempts++;
          break;
        case Labels.Miss:
          stats.Misses++;
          stats.MeleeAttempts++;
          break;
        case Labels.Parry:
          stats.Parries++;
          stats.MeleeAttempts++;
          break;
        case Labels.Riposte:  // Only a defense that stopped the blow counts as a defensive riposte.
          if (!LineModifiersParser.IsStrikethrough(record.ModifiersMask)) stats.RiposteHits++;
          stats.MeleeAttempts++;
          break;
        case Labels.Invulnerable:
          stats.Invulnerable++;
          stats.MeleeAttempts++;
          break;
        case Labels.Proc:
        case Labels.Dot:
        case Labels.Dd:
          stats.SpellHits++;
          break;
        case Labels.Ds:
        case Labels.Rs:
          break;
        default:
          // The number line of a swing whose outcome sentence is already on the row does not open a second attempt.
          if (!swing.AttemptCountedEarlier) stats.MeleeAttempts++;
          newMeleeHit = true;
          break;
      }

      if (CountsAsDamageHit(record.Type)) stats.Hits++;

      if (newMeleeHit)
      {
        // regular hit from a player OR Hits from a pet can do things like Flurry
        if (record.Type == Labels.Melee)
        {
          if (RegularMeleeTypes.ContainsKey(record.SubType) || (record.SubType == "Hits" && isPet))
          {
            stats.RegularMeleeHits++;
          }
          else if (record.SubType == "Shoots")
          {
            stats.BowHits++;
          }
        }

        stats.MeleeHits++;
        if (!LineModifiersParser.IsStrikethrough(record.ModifiersMask)) stats.MeleeUndefended++;
      }

      if (record.Total > 0)
      {
        stats.Total += record.Total;
        stats.Max = Math.Max(stats.Max, record.Total);
        stats.Min = GetMin(stats.Min, record.Total);

        if (newFrame)
        {
          CloseBestSecond(stats);
        }

        stats.BestSecTemp += record.Total;
      }

      // nothing is ever asked for beyond what lands: damage carries no OverTotal (HealRecord does)
      stats.MaxPotentialHit = Math.Max(record.Total, stats.MaxPotentialHit);

      // Misses spend no modifiers. A paired hit spends only the tags not already counted in this selected walk.
      if (parseModifiers && record.Type != Labels.Miss)
      {
        LineModifiersParser.UpdateStats(LineModifiersParser.Unspent(record.ModifiersMask, swing.ModifiersCountedEarlier),
          record.Total, stats, countRiposteHits: !incoming);
      }
    }

    /*
     * Count one heal. Its type is Heal or HoT and nothing else (HealingLineParser writes only those), so there
     * is no label switch to walk and no melee bookkeeping — just the amount, the overheal the line asked for,
     * and whichever modifier bits a heal can carry (Critical, Twincast, Lucky).
     */
    internal static void UpdateHealStats(PlayerSubStats stats, HealRecord record)
    {
      stats.SpellHits++;
      stats.Hits += 1;

      if (record.Total > 0)
      {
        stats.Total += record.Total;
        stats.Max = Math.Max(stats.Max, record.Total);
        stats.Min = GetMin(stats.Min, record.Total);
        stats.BestSecTemp += record.Total;
      }

      /*
       * The paren is what the line ASKED for, so the overheal is the part above what landed - and it cannot be
       * negative. EQ prints some HOT ticks with the paren below the landed amount (`… over time for -146133 (47344)
       * hit points …`, where 146133 is what healed), and an unguarded subtraction posts a negative into Extra, which
       * is the overheal column. HealFact.Overheal clamps the same way at the fact layer.
       */
      if (record.OverTotal > record.Total)
      {
        stats.Extra += record.OverTotal - record.Total;
      }

      stats.MaxPotentialHit = Math.Max(record.Total + record.OverTotal, stats.MaxPotentialHit);

      LineModifiersParser.UpdateStats(record.ModifiersMask, record.Total, stats);
    }

    internal static void MergeStats(PlayerSubStats to, PlayerSubStats from)
    {
      if (to != null && from != null)
      {
        to.BestSec = Math.Max(to.BestSec, from.BestSec);
        to.Absorbs += from.Absorbs;
        to.AbsorbExclusionOverlaps += from.AbsorbExclusionOverlaps;
        to.DamageAbsorbs += from.DamageAbsorbs;
        to.BaneHits += from.BaneHits;
        to.Blocks += from.Blocks;
        to.BowHits += from.BowHits;
        to.Dodges += from.Dodges;
        to.Misses += from.Misses;
        to.Parries += from.Parries;
        // Present on a record like the other outcomes (`INVULNERABLE!` parses to a hit with its own label), listed beside Blocks/Dodges/
        // Parries here - and then absent, so an aggregated row simply kept the first source's count and lost every later one.
        to.Invulnerable += from.Invulnerable;
        to.MeleeAttempts += from.MeleeAttempts;
        to.MeleeHits += from.MeleeHits;
        to.MeleeUndefended += from.MeleeUndefended;
        to.Total += from.Total;
        to.TotalAss += from.TotalAss;
        to.TotalCrit += from.TotalCrit;
        to.TotalFinishing += from.TotalFinishing;
        to.TotalHead += from.TotalHead;
        to.TotalLucky += from.TotalLucky;
        to.TotalNonTwincast += from.TotalNonTwincast;
        to.TotalNonTwincastCrit += from.TotalNonTwincastCrit;
        to.TotalNonTwincastLucky += from.TotalNonTwincastLucky;
        to.TotalRiposte += from.TotalRiposte;
        to.TotalSlay += from.TotalSlay;
        to.Hits += from.Hits;
        to.Max = Math.Max(to.Max, from.Max);
        to.MaxPotentialHit = Math.Max(to.MaxPotentialHit, from.MaxPotentialHit);
        to.Min = GetMin(to.Min, from.Min);
        to.Extra += from.Extra;
        to.AssHits += from.AssHits;
        to.CritHits += from.CritHits;
        to.NonTwincastCritHits += from.NonTwincastCritHits;
        to.NonTwincastLuckyHits += from.NonTwincastLuckyHits;
        // Accumulated like every sibling, not assigned: this primitive folds N sources into one row (the damage summary's Group View and
        // the Damage Breakdown), and an assignment here left the aggregate holding ONLY the last source's value while `BowHits` below it
        // summed - so a group of five rangers printed a double-barb rate computed from one member's double-bow count over all five
        // members' bow swings. Plausible, wrong, and invisible: the percentage always looked like a percentage.
        to.DoubleBowHits += from.DoubleBowHits;
        to.FinishingHits += from.FinishingHits;
        to.FlurryHits += from.FlurryHits;
        to.HeadHits += from.HeadHits;
        to.LuckyHits += from.LuckyHits;
        to.TwincastHits += from.TwincastHits;
        to.Resists += from.Resists;
        to.SpellHits += from.SpellHits;
        to.StrikethroughHits += from.StrikethroughHits;
        to.RiposteHits += from.RiposteHits;
        to.SlayHits += from.SlayHits;
        to.RampageHits += from.RampageHits;
        to.RegularMeleeHits += from.RegularMeleeHits;
        to.TotalSeconds = Math.Max(to.TotalSeconds, from.TotalSeconds);
      }
    }

    /*
     * The boundary step for best-second scratch, in one place: a running second is accumulated in `BestSecTemp` and moves into `BestSec`
     * when the frame ends. Extracted from `UpdateDamageStats` so a cell cache can close its OWN boundary (a partial row must be drained
     * before it is folded - see `MergeStatsRecursive`) without a second copy of the rule drifting away from the walk's.
     */
    internal static void CloseBestSecond(PlayerSubStats stats)
    {
      if (stats is null)
      {
        return;
      }

      stats.BestSec = Math.Max(stats.BestSec, stats.BestSecTemp);
      stats.BestSecTemp = 0;
    }

    /*
     * Fold one PARTIAL row into another: the primitive a cell cache needs, where a refresh re-counts only what is new and hands the rest of
     * the night over as accumulated rows (the design notes are a local working document, not in git; the durable half — the measured case
     * against row-granularity reuse — is docs/DesignNotes.md -> "How much a whole-row cache would actually save").
     *
     * Three rules, each one there because the alternative is silent:
     *
     *   - **Children are reached through the model's own funnels** (`SubStatOf` / `SubStat2Of` / `SubSubStatOf`), never by inserting into a
     *     list directly. That keeps the key rule (`CreateRecordKey`, where ("Spell","Foo") and ("Melee","Foo") are deliberately the SAME row)
     *     and the per-list accelerator consistent with what a live walk would have produced. A folded row must be indistinguishable from a
     *     counted one, or the fold becomes a second implementation of every future column.
     *   - **Extrema fold, they do not replace** — `MergeStats` already takes Max/Min/BestSec that way; nothing below may overwrite them.
     *   - **Nothing derived is copied.** Rates, Dps and percentages are finalize output; the caller runs finalize over the folded row, which
     *     is exactly how Group View already orders reset -> fold -> `CalculateRates`.
     *
     * Requires drained best-second scratch on both sides. `BestSecTemp` holds a running second that a boundary step moves into `BestSec`, so
     * folding an unfinished second would either lose it or count it twice - and a cell snapshot taken mid-second is exactly that. Rather than
     * quietly ignoring the field, ask: an un-drained fold target fails here, by name, instead of printing a plausible best second.
     *
     * NOT covered, deliberately: `TotalSeconds` (a union of ranges the caller recomputes, as Group View does) and anything the walk LEARNS
     * while counting - pet mapping and per-frame history are order-dependent inside a build, so a cell-based build must replay that learning
     * over the new records or take the full-build path. See DesignNotes -> "The three preconditions behind the cell cache".
     */
    internal static void MergeStatsRecursive(PlayerSubStats to, PlayerSubStats from)
    {
      if (to is null || from is null)
      {
        return;
      }

      if (from.BestSecTemp != 0 || to.BestSecTemp != 0)
      {
        throw new InvalidOperationException($"MergeStatsRecursive needs drained best-second scratch on both rows ({to.Name}):"
          + $" target={to.BestSecTemp}, source={from.BestSecTemp}. Close the running second before folding a partial row.");
      }

      MergeStats(to, from);

      to.Ranges.Add(from.Ranges.TimeSegments);
      to.AllRanges.Add(from.AllRanges.TimeSegments);

      foreach (var child in from.SubSubStats)
      {
        MergeStatsRecursive(to.SubSubStatOf(child.Name, child.Type), child);
      }

      if (to is not PlayerStats target || from is not PlayerStats source)
      {
        return;
      }

      foreach (var child in source.SubStats)
      {
        MergeStatsRecursive(target.SubStatOf(child.Name, child.Type), child);
      }

      foreach (var child in source.SubStats2)
      {
        MergeStatsRecursive(target.SubStat2Of(child.Name, child.Type), child);
      }

      foreach (var special in source.Specials)
      {
        target.Specials.TryAdd(special.Key, special.Value);
      }

      foreach (var resist in source.ResistCounts)
      {
        var into = target.ResistCounts.GetOrAdd(resist.Key, _ => new ConcurrentDictionary<string, int>());
        foreach (var count in resist.Value)
        {
          into.AddOrUpdate(count.Key, count.Value, (_, existing) => existing + count.Value);
        }
      }

      foreach (var death in source.Deaths)
      {
        target.Deaths.Add(death);
      }
    }

    internal static void CalculateRates(PlayerSubStats stats, PlayerStats raidStats, PlayerStats subStats)
    {
      // An all-rune selection still has connections even though no damaging hit exists.
      stats.MeleeHitRate = stats.MeleeAttempts > 0
        ? (float)Math.Round(((double)stats.MeleeHits + stats.Absorbs) / stats.MeleeAttempts * 100, 2) : 0;

      if (stats.Hits > 0)
      {
        stats.Potential = stats.Total + stats.Extra;
        stats.Dps = RatePerSecond(stats.Total, stats.TotalSeconds);
        stats.Sdps = RatePerSecond(stats.Total, raidStats.TotalSeconds);
        stats.Pdps = RatePerSecond(stats.Potential, stats.TotalSeconds);
        stats.Avg = (long)Math.Round(Convert.ToDecimal(stats.Total) / stats.Hits, 2);

        if ((stats.CritHits - stats.LuckyHits) is var nonLucky and > 0)
        {
          stats.AvgCrit = (long)Math.Round(Convert.ToDecimal(stats.TotalCrit) / nonLucky, 2);
        }

        if (stats.LuckyHits > 0)
        {
          stats.AvgLucky = (long)Math.Round(Convert.ToDecimal(stats.TotalLucky) / stats.LuckyHits, 2);
        }

        if (stats.NonTwincastCritHits > 0)
        {
          stats.AvgNonTwincastCrit = (long)Math.Round(Convert.ToDecimal(stats.TotalNonTwincastCrit) / stats.NonTwincastCritHits, 2);
        }

        if (stats.NonTwincastLuckyHits > 0)
        {
          stats.AvgNonTwincastLucky = (long)Math.Round(Convert.ToDecimal(stats.TotalNonTwincastLucky) / stats.NonTwincastLuckyHits, 2);
        }

        if (stats.Potential > 0)
        {
          stats.ExtraRate = (float)Math.Round((float)stats.Extra / stats.Potential * 100, 2);
        }

        if ((stats.Hits - stats.TwincastHits) is var nonTwincast and > 0)
        {
          stats.AvgNonTwincast = (long)Math.Round(Convert.ToDecimal(stats.TotalNonTwincast) / nonTwincast, 2);
        }

        stats.CritRate = (float)Math.Round((float)stats.CritHits / stats.Hits * 100, 2);
        stats.LuckRate = (float)Math.Round((float)stats.LuckyHits / stats.Hits * 100, 2);

        // All Regular Melee Hits are MeleeHits but not the reverse
        if (stats.RegularMeleeHits > 0)
        {
          stats.FlurryRate = (float)Math.Round((float)stats.FlurryHits / stats.RegularMeleeHits * 100, 2);
        }

        if (stats.MeleeHits > 0)
        {
          stats.RiposteRate = (float)Math.Round((float)stats.RiposteHits / stats.MeleeHits * 100, 2);
          stats.RampageRate = (float)Math.Round((float)stats.RampageHits / stats.MeleeHits * 100, 2);
        }

        if (stats.BowHits > 0)
        {
          stats.DoubleBowRate = (float)Math.Round((float)stats.DoubleBowHits / stats.BowHits * 100, 2);
        }

        if (stats.MeleeAttempts > 0)
        {
          // Widen before subtraction; paired defense/absorb exclusions overlap, so deduct their swing only once.
          var accuracyAttempts = (long)stats.MeleeAttempts - stats.Parries - stats.Dodges - stats.Blocks
            - stats.Invulnerable - stats.Absorbs + stats.AbsorbExclusionOverlaps;
          stats.MeleeAccRate = accuracyAttempts > 0
            ? (float)Math.Round((double)stats.MeleeHits / accuracyAttempts * 100, 2) : 0;
        }

        if (stats.SpellHits > 0)
        {
          var tcMulti = stats.Type == Labels.Dd ? 2 : 1;
          stats.TwincastRate = (float)Math.Round((float)stats.TwincastHits / stats.SpellHits * tcMulti * 100, 2);
          stats.TwincastRate = (float)(stats.TwincastRate > 100.0 ? 100.0 : stats.TwincastRate);
          stats.ResistRate = (float)Math.Round((float)stats.Resists / (stats.SpellHits + stats.Resists) * 100, 2);
        }

        if (subStats is { Total: > 0 })
        {
          stats.Percent = (float)Math.Round((float)stats.Total / subStats.Total * 100, 2);
          stats.Sdps = RatePerSecond(stats.Total, subStats.TotalSeconds);
        }
        else if (subStats == null)
        {
          stats.Sdps = RatePerSecond(stats.Total, raidStats.TotalSeconds);
        }
      }
    }

    internal static void CalculatePercentOfRaid(PlayerSubStats stats, PlayerStats raidTotals)
    {
      if (raidTotals.Total > 0)
      {
        stats.PercentOfRaid = (float)Math.Round((float)stats.Total / raidTotals.Total * 100, 2);
      }
    }

    internal static void UpdateCalculations(PlayerSubStats stats, PlayerStats raidTotals,
      ConcurrentDictionary<string, int> resistCounts = null, PlayerStats superStats = null)
    {
      if (superStats != null)
      {
        if (resistCounts != null && resistCounts.TryGetValue(stats.Name, out var value))
        {
          stats.Resists = value;
        }
      }

      CalculateRates(stats, raidTotals, superStats);

      CalculatePercentOfRaid(stats, raidTotals);

      /*
       * The running total for the second in progress, folded into the best. It is NOT zeroed here, and that is load-bearing rather than
       * untidiness: this routine runs when a report goes OUT, and the accumulator it drains is the one the next batch of records still has to
       * write into. Zeroing made a publish destructive — 100 damage published, 60 more arriving in the SAME second, and the name's best second
       * came back as 60 where one uninterrupted pass says 160 (`StatResumeTest.APublishedReportLeavesTheCurrentSecondAbleToGrow`, red against
       * the old shape). Nothing publishes twice per build today, so nothing but that test can see it; an incremental refresh publishes on every
       * tick, which is why the accumulator and the published report have to be different things.
       *
       * Leaving it alone costs nothing: folding is `Math.Max`, so re-folding the same running total is idempotent, and the day the count moves to
       * a new second the caller's frame (`newFrame`) folds and clears it exactly as before — which `ANewSecondAfterAPublishStartsFresh` pins from
       * the other side, because "never drain" would be as wrong as "always drain".
       */
      if (stats.BestSecTemp > 0) stats.BestSec = Math.Max(stats.BestSec, stats.BestSecTemp);

      // handle sub stats
      if (stats is PlayerStats playerStats)
      {
        foreach (var subStat in CollectionsMarshal.AsSpan(playerStats.SubStats))
        {
          UpdateCalculations(subStat, raidTotals, resistCounts, playerStats);
        }

        // optional stats
        foreach (var subStat2 in CollectionsMarshal.AsSpan(playerStats.SubStats2))
        {
          UpdateCalculations(subStat2, raidTotals, resistCounts, playerStats);

          foreach (var subSubStats in CollectionsMarshal.AsSpan(subStat2.SubSubStats))
          {
            UpdateCalculations(subSubStats, raidTotals, resistCounts, playerStats);
          }
        }
      }
    }

    internal static void PopulateSpecials(PlayerStats raidStats, bool includeResists = false)
    {
      raidStats.ResistCounts.Clear();
      raidStats.Specials.Clear();
      raidStats.Deaths.Clear();

      var resistStart = 0;
      var specialStart = 0;
      var deathStart = 0;
      var allResists = includeResists ? RecordsStore.Instance.GetAllResists().ToList() : [];
      var allSpecials = RecordsStore.Instance.GetAllSpecials().ToList();
      var allDeaths = RecordsStore.Instance.GetAllDeaths().ToList();
      var temp = new HashSet<IAction>();
      var actions = new List<IAction>();
      var usedSpecials = new HashSet<int>();
      var usedDeaths = new HashSet<int>();

      foreach (var segment in raidStats.AllRanges.TimeSegments)
      {
        actions.Clear();
        var offsetBegin = segment.BeginTime - SpecialOffset;
        if (specialStart > -1 && specialStart < allSpecials.Count)
        {
          specialStart = allSpecials.FindIndex(specialStart, special => special.Item1 >= offsetBegin);
          if (specialStart > -1)
          {
            for (var j = specialStart; j < allSpecials.Count; j++)
            {
              if (allSpecials[j].Item1 > segment.EndTime) break;
              if (allSpecials[j].Item1 >= offsetBegin && allSpecials[j].Item1 <= segment.EndTime)
              {
                specialStart = j + 1;
                if (usedSpecials.Add(j))
                {
                  actions.Add(allSpecials[j].Item2);
                }
              }
            }
          }
        }

        offsetBegin = segment.BeginTime;
        var offsetEnd = segment.EndTime + DeathOffset;
        if (deathStart > -1 && deathStart < allDeaths.Count)
        {
          deathStart = allDeaths.FindIndex(deathStart, death => death.Item1 >= offsetBegin);
          if (deathStart > -1)
          {
            for (var j = deathStart; j < allDeaths.Count; j++)
            {
              if (allDeaths[j].Item1 > offsetEnd) break;
              if (allDeaths[j].Item1 >= offsetBegin && allDeaths[j].Item1 <= offsetEnd)
              {
                deathStart = j + 1;
                if (usedDeaths.Add(j))
                {
                  actions.Add(allDeaths[j].Item2);
                  raidStats.Deaths.Add(new DeathEvent
                  {
                    BeginTime = allDeaths[j].Item1,
                    Record = allDeaths[j].Item2
                  });
                }
              }
            }
          }
        }

        offsetBegin = segment.BeginTime;
        offsetEnd = segment.EndTime;
        if (resistStart > -1 && resistStart < allResists.Count)
        {
          resistStart = allResists.FindIndex(resistStart, resist => resist.Item1 >= offsetBegin);
          if (resistStart > -1)
          {
            for (var j = resistStart; j < allResists.Count; j++)
            {
              if (allResists[j].Item1 > offsetEnd) break;
              if (allResists[j].Item1 >= offsetBegin && allResists[j].Item1 <= offsetEnd)
              {
                var resist = allResists[j].Item2;
                resistStart = j;

                /*
                 * A resist with no caster or no spell cannot key these maps: ConcurrentDictionary throws on a null key,
                 * and that throw took the WHOLE board build down — see MiscLineParser's `resisted` branch, where a blank
                 * Player Name used to mint exactly that record. The parser no longer writes one, but a store restored from
                 * an older session still holds them, so the reader refuses rather than trusting what it was handed.
                 */
                if (string.IsNullOrEmpty(resist.Attacker) || string.IsNullOrEmpty(resist.Spell)) continue;

                if (!raidStats.ResistCounts.TryGetValue(resist.Attacker, out var perPlayer))
                {
                  perPlayer = new ConcurrentDictionary<string, int>();
                  raidStats.ResistCounts[resist.Attacker] = perPlayer;
                }

                if (perPlayer.TryGetValue(resist.Spell, out var currentCount))
                {
                  perPlayer[resist.Spell] = currentCount + 1;
                }
                else
                {
                  perPlayer[resist.Spell] = 1;
                }
              }
            }
          }
        }

        foreach (var action in actions)
        {
          if (!temp.Contains(action))
          {
            string code = null;
            string player = null;

            if (action is DeathRecord death)
            {
              player = death.Killed;
              code = "X";
            }
            else if (action is SpecialRecord spell)
            {
              player = spell.Player;
              code = spell.Code;
            }

            if (!string.IsNullOrEmpty(player) && !string.IsNullOrEmpty(code))
            {
              if (raidStats.Specials.TryGetValue(player, out var special))
              {
                raidStats.Specials[player] = special + code;
              }
              else
              {
                raidStats.Specials[player] = code;
              }
            }

            temp.Add(action);
          }
        }
      }
    }

    /*
     * The seconds during which any of these players was active - a group's uptime, and anything else that wants the union of several ranges. It is
     * meant to be called on every pass over the members: adding or removing a player needs no bookkeeping because nothing is cached.
     *
     * MergeMemberRanges copies each member's spans into the result (TimeRange.Add(TimeRange)) so computing a group total cannot lengthen the spans of
     * the players it summarises. It unions rather than sums: two players fighting in the same second are one second of activity.
     */
    internal static TimeRange MergeMemberRanges(IEnumerable<PlayerStats> members)
    {
      var union = new TimeRange();

      if (members is not null)
      {
        foreach (var member in members)
        {
          union.Add(member?.Ranges);
        }
      }

      return union;
    }

    internal static TimeRange FilterTimeRange(TimeRange range, double minTime, double maxTime)
    {
      TimeRange result;

      if (!double.IsNaN(maxTime) || !double.IsNaN(minTime))
      {
        result = new TimeRange();
        range.TimeSegments.ForEach(segment =>
        {
          if ((double.IsNaN(minTime) || segment.BeginTime >= minTime) && (double.IsNaN(maxTime) || segment.EndTime <= maxTime))
          {
            // A copy, not the caller's object. Add() welds what it is given, and the span handed over would keep widening in this list's merges - which
            // would be quietly worse since the tick rule moved into Add, because a weld now reaches a few seconds further than an overlap did.
            result.Add(new TimeSegment(segment.BeginTime, segment.EndTime));
          }
          else if ((double.IsNaN(minTime) || segment.BeginTime >= minTime) && maxTime >= segment.BeginTime)
          {
            result.Add(new TimeSegment(segment.BeginTime, maxTime));
          }
          else if ((double.IsNaN(maxTime) || segment.EndTime <= maxTime) && minTime <= segment.EndTime)
          {
            result.Add(new TimeSegment(minTime, segment.EndTime));
          }
          else if (segment.BeginTime < minTime && segment.EndTime > maxTime)
          {
            result.Add(new TimeSegment(minTime, maxTime));
          }
        });
      }
      else
      {
        result = range;
      }

      return result;
    }

    internal static bool IsHitType(string type)
    {
      var isHitType = true;
      if (!string.IsNullOrEmpty(type))
      {
        switch (type)
        {
          case Labels.Absorb:
          case Labels.DamageAbsorb:
          case Labels.Dodge:
          case Labels.Invulnerable:
          case Labels.Miss:
          case Labels.Parry:
          case Labels.Riposte:
            isHitType = false;
            break;
        }
      }
      return isHitType;
    }

    internal static string RaidGroupName(int groupId) => groupId < 1 ? "Unassigned Group" : $"Raid Group {groupId}";

    internal static void CalculateRaidGroup(GroupEntry group, PlayerStats raidTotals)
    {
      ResetPlayerStats(group);
      foreach (var member in group.Members) MergeStats(group, member);
      var covered = MergeMemberRanges(group.Members);
      group.TotalSeconds = covered.GetTotal();
      (group.BestSec, group.BusySeconds) = DamageSecondTotals.MeasureGroup(group.Members, covered);
      CalculateRates(group, raidTotals, null);
      CalculatePercentOfRaid(group, raidTotals);
    }

    internal static void ResetPlayerStats(PlayerStats stats)
    {
      stats.Total = 0;
      stats.Hits = 0;
      stats.Max = 0;
      stats.Min = 0;
      stats.TotalSeconds = 0;
      stats.Dps = 0;
      stats.Sdps = 0;
      stats.Pdps = 0;
      stats.CritHits = 0;
      stats.LuckyHits = 0;
      stats.DoubleBowHits = 0;
      stats.FinishingHits = 0;
      stats.FlurryHits = 0;
      stats.HeadHits = 0;
      stats.RampageHits = 0;
      stats.RegularMeleeHits = 0;
      stats.RiposteHits = 0;
      stats.SlayHits = 0;
      stats.StrikethroughHits = 0;
      stats.TwincastHits = 0;
      stats.BaneHits = 0;
      stats.AssHits = 0;
      stats.NonTwincastCritHits = 0;
      stats.NonTwincastLuckyHits = 0;
      stats.Absorbs = 0;
      stats.AbsorbExclusionOverlaps = 0;
      stats.DamageAbsorbs = 0;
      stats.Blocks = 0;
      stats.Dodges = 0;
      stats.Misses = 0;
      stats.Parries = 0;
      stats.Invulnerable = 0;
      stats.MeleeAttempts = 0;
      stats.MeleeHits = 0;
      stats.MeleeUndefended = 0;
      stats.SpellHits = 0;
      stats.Resists = 0;
      stats.Extra = 0;
      stats.TotalAss = 0;
      stats.TotalCrit = 0;
      stats.TotalFinishing = 0;
      stats.TotalHead = 0;
      stats.TotalLucky = 0;
      stats.TotalNonTwincast = 0;
      stats.TotalNonTwincastCrit = 0;
      stats.TotalNonTwincastLucky = 0;
      stats.TotalRiposte = 0;
      stats.TotalSlay = 0;
    }

    private static void AddTimeEntry(ConcurrentDictionary<string, TimeRange> ranges, KeyValuePair<string, TimeSegment> entry)
    {
      if (ranges.TryGetValue(entry.Key, out var range))
      {
        range.Add(new TimeSegment(entry.Value.BeginTime, entry.Value.EndTime));
      }
      else
      {
        // make sure to copy the time segment and not just use the one in the Fight
        ranges[entry.Key] = new TimeRange(new TimeSegment(entry.Value.BeginTime, entry.Value.EndTime));
      }
    }

    // Amounts, not counts: the smallest non-zero amount seen, on the same domain a hit carries.
    private static long GetMin(long to, long from)
    {
      if (to == 0 && from > 0)
      {
        return from;
      }

      if (from == 0 && to > 0)
      {
        return to;
      }

      return Math.Min(to, from);
    }
  }
}
