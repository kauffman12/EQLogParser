#nullable enable annotations

using System;
using System.Collections.Generic;
using System.ComponentModel;

using EQLogParser;

namespace EQLogParser
{
  // One row of the derived fight list: a fight, or an inactivity divider (D5 — legacy's
  // IsInactivity pseudo-row shape: "Inactivity > mm:ss"). Strings are formatted once at build
  // time; the grid binds plain properties.
  // INotifyPropertyChanged is LOAD-BEARING as an interface, not just as an event: WPF's binding engine checks
  // whether the item IMPLEMENTS the interface and never looks for a bare `PropertyChanged` event by name. A row
  // class that declares the event without implementing it fails SILENTLY — every realized row keeps its painted
  // value while only rows realized AFTER the change (scrolled into view) show it. That is exactly how the search
  // mark stopped moving between visible rows: cycling worked, ScrollInView was a correct no-op, and the green
  // appeared only on the row scrolled to. DerivedFightRowTest pins the interface.
  internal sealed class DerivedFightRow : INotifyPropertyChanged
  {
    // Row numbers are not data: the grid's row-header template shows the live position, exactly
    // like the current Fight Table - divider rows count, hidden dividers renumber. No `No` field.
    public bool IsDivider { get; init; }

    /*
     * What identifies this row from one derive pass to the next. For a fight it is the pair the selection restore already
     * trusted (name + start time - see FightTable.FightKey for why the row number cannot be it); for an inactivity divider it is
     * where the gap starts, which is stable while its LABEL grows: "Inactivity > 5 minutes" becoming "> 7 minutes" is the same gap
     * measured against a newer fact, and keying on the text would count it as a row leaving and another arriving.
     *
     * The key is stamped at build time because only the builder knows which kind of row this is and what its gap begins at; RowPatch
     * then asks for nothing but this string.
     */
    internal string Key { get; init; } = string.Empty;

    /*
     * The number this row SORTS by: the same clock every derived field is written against, in seconds on the .NET DateTime
     * scale (`DateUtil.ToDotNetSeconds`). "Initial Hit Time" prints a FORMATTED string ("MMM dd HH:mm:ss") and a grid sorting
     * that text sorts it ALPHABETICALLY — month names answer Apr, Aug, Dec, Feb, Jan..., December lands between August and
     * February, and the year is not in the cell at all, so two rows a year apart are indistinguishable and no order of the
     * text can place them. Within one month the text happens to come out chronological (fixed-width, zero-padded pieces),
     * which is how this survived until somebody sorted across a month boundary.
     *
     * A divider carries where its GAP starts — the moment the section it divides began — because the projection publishes
     * fights in chronological order (`FightProjection` sorts on `BeginTime`), so a sorted grid lands each divider beside the
     * fights it split instead of dropping every one at the top with an empty cell.
     *
     * Init-only, and that is honest rather than lazy: both row keys are stamped FROM these values (`Key` carries
     * `BeginTime`, a divider's key carries its gap start), so two rows that patch into one another cannot disagree about
     * their clock — which is the whole reason this is not a display field with change notification.
     */
    internal double BeginSeconds { get; init; }

    // Displayed cells. Settable with change notification so a derive pass can update a row IN PLACE (RowPatch) instead of handing
    // the grid a new object for it: the setter is where "did this cell change?" gets answered, per cell.
    private string _name = string.Empty;
    private string _identity = string.Empty;
    private string _source = string.Empty;
    private string _begin = string.Empty;
    private string _last = string.Empty;
    private string _duration = string.Empty;
    private string _status = string.Empty;
    private string _tooltip = string.Empty;
    private long _damage;
    private long _hits;

    public string Name { get => _name; set => Set(ref _name, value); }
    public string Identity { get => _identity; set => Set(ref _identity, value); }
    public string Source { get => _source; set => Set(ref _source, value); }
    public string Begin { get => _begin; set => Set(ref _begin, value); }
    public string Last { get => _last; set => Set(ref _last, value); }
    public string Duration { get => _duration; set => Set(ref _duration, value); }

    // Numeric so grid sorting is numeric.
    public long Damage { get => _damage; set => Set(ref _damage, value); }
    public long Hits { get => _hits; set => Set(ref _hits, value); }
    public string Status { get => _status; set => Set(ref _status, value); }

    // The row search highlighted. The one live property on an otherwise value-object row - it changes after
    // construction, which is why the grid's DataTrigger reaches it through PropertyChanged (legacy's own
    // Fight.IsSearchResult works the same way — and legacy's Fight really does implement the interface).
    private bool _isSearchResult;

    public bool IsSearchResult
    {
      get => _isSearchResult;
      set
      {
        if (_isSearchResult == value) return;
        _isSearchResult = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSearchResult)));
      }
    }

    public event PropertyChangedEventHandler PropertyChanged;

    /*
     * Everything the row SHOWS, compared cell by cell. Used by RowPatch to decide whether this row needs anything at all: on a live
     * raid night roughly 95 % of rows come back identical and get no write, no notification and no grid work (measured: median 42
     * changed rows of ~770; docs/DesignNotes.md → "Would an equality gate have saved anything?"). `Key`, `IsDivider` and
     * `IsSearchResult` are deliberately NOT part of it — the first two define identity, and the third is the reader's own mark, which a
     * rebuild must not be able to erase by arriving with a fresh one.
     */
    internal bool SameDisplayAs(DerivedFightRow other) =>
      Name == other.Name && Identity == other.Identity && Source == other.Source && Begin == other.Begin
      && Last == other.Last && Duration == other.Duration && Damage == other.Damage && Hits == other.Hits
      && Status == other.Status && TooltipText == other.TooltipText;

    /*
     * Copy the displayed cells (and the fight behind them) from the pass that just arrived, notifying per cell through the setters.
     * `Fight` rides along because a selection is materialized from it: leaving the OLD object here would keep feeding the boards last
     * pass's numbers to a row whose cells just moved. The instance stays, the data does not.
     */
    internal void CopyDisplayFrom(DerivedFightRow source)
    {
      Name = source.Name;
      Identity = source.Identity;
      Source = source.Source;
      Begin = source.Begin;
      Last = source.Last;
      Duration = source.Duration;
      Damage = source.Damage;
      Hits = source.Hits;
      Status = source.Status;
      TooltipText = source.TooltipText;
      Fight = source.Fight;
    }

    private void Set<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string name = "")
    {
      if (EqualityComparer<T>.Default.Equals(field, value)) return;
      field = value;
      PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /*
     * The row tooltip the grid's TemplateToolTip binds, in legacy's exact shape (FightManager):
     *   "#Hits To Players: t, #Hits From Players: f, Time Alive: Ns"
     * Duration and hits left the columns with this table's slim-down to the legacy three, so they live here.
     * The hits-to-players number is not DerivedFight.TankHits - FightProjection never stamps that field - it
     * is the count of facts aimed AT the name, which is what FightManager counted unconditionally (outcomes
     * included), and the damage index already keeps those ordinals for the tank board. The end status rides
     * on the end when there is one, since no column shows it any more either.
     */
    public string TooltipText { get => _tooltip; set => Set(ref _tooltip, value); }

    // The row's data, for the one thing the grid has to be able to DO right now: hand a selection to a
    // stats run. Formatted strings are what the grid shows; this is what a selection means. Settable because a patched row keeps its
    // object and must still point at the CURRENT pass's fight (CopyDisplayFrom), or the boards under a selection go stale by one pass.
    internal DerivedFight Fight { get; set; }
  }

  internal sealed class DerivedSnapshot
  {
    /*
     * WHICH capture wrote this snapshot, carried on the announcement itself (DeriveEngine.SessionId). Stamped by
     * DeriveEngine, the only production producer.
     *
     * Dispose does not join a derive pass that is already running, so the session belonging to the log you just closed
     * can hand its rows to every listener a moment AFTER the new one opened. A panel that repaints on `Derived`
     * without asking who sent it therefore shows the dead capture over the live one — which is what "Clear All leaves the
     * list full" and "the old raid stays up while the new file loads" turned out to be. A test-built snapshot carries 0
     * and is treated as belonging to whatever session is current; production stamps every one.
     */
    internal int SessionId;

    /// <summary>False for a pass made by a capture that is no longer open: nothing on screen may apply it.</summary>
    internal bool FromLiveSession => SessionId == 0 || SessionId == (DeriveEngine.Active?.SessionId ?? 0);

    public List<DerivedFightRow> Rows = [];
    public int FightCount;
    public long FactCount;
    // Captured damage processed by this pass, not the live table's growing count or the heal/evidence tally.
    internal int DamageFactCount;
    internal OverlayPendingActivity PendingActivity;

    /*
     * What a board would SEE in this pass, as opposed to what evidence the rules hold (`EntityTimeline.AnswerStamp`). The fight
     * list compares this for "content moved under my selection", because the difference between the two questions is a wasted
     * multi-second rebuild: each Full pass reseeds its timeline from memory the FIRST pass wrote, so the second pass legitimately
     * holds new evidence tuples whose answers are identical - measured as a select-all whose boards built twice over byte-identical
     * inputs (708 rows, 2,647,774 heals both times). Test-built snapshots carry 0, which means "no answer stamp was taken" and sends
     * the reader back to the evidence stamp rather than silently comparing zeros.
     */
    internal long AnswerStamp;
    public double ElapsedMs;
    public DateTime DerivedAt;

    /*
     * The verdicts this pass answered with, published FROZEN (DeriveEngine.Classify calls Freeze before handing the instance out):
     * boards, panes and the meter's suffix scans read it from other threads without a lock. An operator's verdict therefore does not
     * edit this object — it goes to IdentityOverrideStore and asks for a fresh pass, which replays it into the NEXT timeline.
     */
    internal EntityTimeline Timeline;

    // What a selection needs in order to become stats input: the captured facts of THIS pass and, per
    // fight, which of them were aimed at its own name. Both belong to the snapshot rather than to the
    // session because a re-derive replaces the projection wholesale — rows from the old list must never
    // be materialized against the new one's classification.
    internal DamageFactTable Facts;
    internal FightFactIndex DamageIndex;

    /*
     * The heal stream as of this pass. Nothing is displayed from it yet — that is the heal projection's job —
     * but a snapshot has to be able to say what was captured, and a selection has to be materializable
     * against the same pass that made its rows (the damage index above exists for exactly that reason).
     */
    internal HealFactTable Heals;

    /*
     * The projection in full, including the rows the grid hides (CharmPetRows: a charmed mob's own output is our
     * pet's work, not an encounter). Rows are shown from Visible() but a click's stats build has to see all of
     * them, or hiding would delete the charmer's +Pets damage.
     */
    internal IReadOnlyList<DerivedFight> AllFights = [];
  }

  /*
   * What a live session keeps between derive passes so an unchanged row costs nothing to draw. (2026-11, measured by the workflow
   * rather than a profiler: a raid hands this class two passes a second, and every pass walked EVERY row the capture has ever made —
   * a night of ~4,000 rows is ~8,000 fresh row objects and roughly six formatted strings each, per second, whether or not anybody
   * clicked. That gen-0 traffic is what Process Explorer shows climbing during a live pull.)
   *
   * The rule is narrow on purpose: a row is reused ONLY when the underlying `DerivedFight` is the same object AND every value the row
   * prints is unchanged — identity, source, both hit counts, status, times. Then, and only then, are the values identical by
   * definition, so handing back the SAME instance is invisible to the grid: nothing changed, so nothing has to be announced.
   * Anything different allocates exactly as before.
   *
   * It is deliberately NOT static. A carried row holds its `DerivedFight`, and a closed log's fights are the thing `Dispose` promises
   * to let go (see DerivedSnapshot.SessionId and "no surface may hold a DeriveEngine past its session"); this lives on the engine
   * instance and dies with it. Entries for rows that left the list are swept when they outnumber live rows twofold, so a capture that
   * churned names cannot grow without bound.
   */
  internal sealed class DerivedRowCarry
  {
    internal sealed class Entry(DerivedFight fight, DerivedFightRow row, IdentityKind identity, string source,
      int tankHits, double lastTime, long damage, uint hits)
    {
      internal readonly DerivedFight Fight = fight;
      internal readonly DerivedFightRow Row = row;
      internal readonly IdentityKind Identity = identity;
      internal readonly string Source = source;
      internal readonly int TankHits = tankHits;
      internal readonly double LastTime = lastTime;
      internal readonly long Damage = damage;
      internal readonly uint Hits = hits;
      internal int Pass;

      // Every input the row's printed fields are computed from. Reference equality on the fight is the cheap half;
      // the numbers are the rest, because a continued live row is the same object with bigger totals.
      internal bool Matches(DerivedFight other, IdentityKind identity, string source, int tankHits)
        => ReferenceEquals(Fight, other)
           && Identity == identity && Source == source && TankHits == tankHits
           && LastTime == other.LastTime && Damage == other.DamageToOwner && Hits == other.DamageHits;
    }

    // Dividers carry their gap; their only field is the formatted silence inside it.
    internal sealed class DividerEntry(double gapFrom, double gapTo, DerivedFightRow row) 
    {
      internal readonly DerivedFightRow Row = row;
      internal int Pass;
      internal bool Matches(double from, double to) => gapFrom == from && gapTo == to;
    }

    private readonly Dictionary<string, Entry> _rows = []; // OrdinalIgnoreCase: the keys embed a name.
    private readonly Dictionary<string, DividerEntry> _dividers = [];
    private int _pass;

    internal int RowCount => _rows.Count;
    internal Entry? Find(string key) => _rows.TryGetValue(key, out var e) ? e : null;
    internal DividerEntry? FindDivider(string key) => _dividers.TryGetValue(key, out var e) ? e : null;
    internal void Put(string key, Entry entry) => _rows[key] = entry;
    internal void PutDivider(string key, DividerEntry entry) => _dividers[key] = entry;

    /// <summary>Marks the start of a pass; entries not touched by it are swept once they pile up.</summary>
    internal int BeginPass() => ++_pass;

    internal void Sweep(int liveRows)
    {
      if (_rows.Count <= liveRows * 2 && _dividers.Count <= liveRows * 2) return;

      List<string>? stale = null;
      foreach (var pair in _rows)
        if (pair.Value.Pass != _pass) (stale ??= []).Add(pair.Key);
      if (stale is not null) foreach (var key in stale) _rows.Remove(key);

      stale = null;
      foreach (var pair in _dividers)
        if (pair.Value.Pass != _pass) (stale ??= []).Add(pair.Key);
      if (stale is not null) foreach (var key in stale) _dividers.Remove(key);
    }
  }

  internal static class DerivedFightRows
  {
    public static DerivedSnapshot Build(IReadOnlyList<DerivedFight> fights, EntityTimeline timeline, long factCount,
      DamageFactTable facts, FightFactIndex damageIndex, DerivedRowCarry? carry = null)
    {
      var damageFactCount = facts?.FactCount ?? 0;
      var snapshot = new DerivedSnapshot
      {
        AnswerStamp = timeline?.AnswerStamp() ?? 0L,
        FactCount = factCount,
        DamageFactCount = damageFactCount,
        PendingActivity = new OverlayPendingActivity(damageFactCount),
        DerivedAt = DateTime.Now,
        Timeline = timeline,
        Facts = facts,
        DamageIndex = damageIndex,
      };

      snapshot.AllFights = fights;
      var pass = carry?.BeginPass() ?? 0;

      foreach (var (isDivider, gapFrom, gapTo, fight) in Sectionizer.ToDisplayRows(CharmPetRows.Visible(fights)))
      {
        if (isDivider)
        {
          var dKey = DividerKey(gapFrom);
          if (carry?.FindDivider(dKey) is { } held && held.Matches(gapFrom, gapTo))
          {
            held.Pass = pass;
            snapshot.Rows.Add(held.Row);
            continue;
          }

          var divider = new DerivedFightRow
          {
            IsDivider = true,
            Key = dKey,
            BeginSeconds = gapFrom,
            Name = "Inactivity > " + DateUtil.FormatGeneralTime(Math.Max(0, gapTo - gapFrom)),
          };
          carry?.PutDivider(dKey, new DerivedRowCarry.DividerEntry(gapFrom, gapTo, divider) { Pass = pass });
          snapshot.Rows.Add(divider);
          continue;
        }

        snapshot.FightCount++;
        var identity = timeline.IdentityWithSource(fight.Name, out var source);
        var tankHits = damageIndex.TankingOrdinalCount(fight);
        var key = FightKey(fight);

        // Unchanged since the last pass, down to the object: same fight, same identity answer, same numbers. Reusing the row is
        // invisible precisely because every value on it is identical — no field moved, so there is nothing for the grid to learn.
        if (carry?.Find(key) is { } carried && carried.Matches(fight, identity, source ?? string.Empty, tankHits))
        {
          carried.Pass = pass;
          snapshot.Rows.Add(carried.Row);
          continue;
        }

        var status = StatusOf(fight);
        var tooltip = $"#Hits To Players: {damageIndex.TankingOrdinalCount(fight)}, "
                    + $"#Hits From Players: {fight.DamageHits}, Time Alive: {(long)fight.DurationSeconds}s";
        if (status.Length > 0)
          tooltip += $", {status}";
        var row = new DerivedFightRow
        {
          Key = FightKey(fight),
          BeginSeconds = fight.BeginTime,
          Name = fight.Name,
          Identity = identity.ToString(),
          Source = source ?? string.Empty,
          Begin = fight.BeginTimeString,
          Last = DateUtil.FormatDotNetDateSeconds(fight.LastTime),
          /*
           * Seconds, not words. FormatGeneralTime is the fuzzy "5 minutes" formatter, and on this column it was
           * worse than approximate: under a minute it returns an empty string (so the 46-second first life of
           * Waxwork Abolishion showed no duration at all), and 112 s and 162 s both read "1 minute"/"2 minutes",
           * which is no way to compare two pulls. The legacy grid has no duration column — the seconds lived in the
           * row tooltip (`Time Alive: 46s`) — so this is the engine's own number and it might as well be exact.
           *
           * And it counts them the way the product counts them: INCLUSIVE (DerivedFight.DurationSeconds), which is
           * what makes this cell agree with the tooltip of the legacy row above it and, one click away, with the
           * damage summary's DPS denominator. An exclusive span here would print "00:00" for a mob hit once inside a
           * second while its own board says "Time Alive: 1s" and divides by one second.
           */
          Duration = DateUtil.FormatTicks(TimeSpan.FromSeconds(fight.DurationSeconds).Ticks,
                                         DateUtil.TimeFormat.HMSCompact),
          Damage = fight.DamageToOwner,
          Hits = fight.DamageHits,
          Status = status,
          TooltipText = tooltip,
          Fight = fight,
        };
        carry?.Put(key, new DerivedRowCarry.Entry(fight, row, identity, source ?? string.Empty, tankHits,
                                                 fight.LastTime, row.Damage, fight.DamageHits) { Pass = pass });
        snapshot.Rows.Add(row);
      }

      carry?.Sweep(snapshot.FightCount);
      return snapshot;
    }

    // The two key shapes, in one place so a fight row and a divider row cannot drift into colliding keys (a collision is what RowPatch
    // refuses outright - it cannot guess which of two rows an incoming one is).
    internal static string FightKey(DerivedFight fight) => $"F:{fight.Name}\u0000{fight.BeginTime.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)}";

    internal static string DividerKey(double gapFrom) =>
      $"D:{gapFrom.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)}";

    /*
     * How the list orders "Initial Hit Time": BY THE CLOCK, never by the printed text — see DerivedFightRow.BeginSeconds for
     * why the text cannot answer it (month NAMES sort alphabetically, and the year is not in the cell). This is what the grid's
     * sort comparer calls, so every door into a sort — a header click, a restored arrangement, any later caller — reads one order.
     *
     * Total, and deliberately independent of Syncfusion's sort stability: fights come before dividers on a shared second (a
     * divider separates, so it belongs after whatever it follows), and the name breaks any remaining tie so two rows cannot trade
     * places between two sorts of the same data.
     */
    internal static int CompareByBegin(DerivedFightRow a, DerivedFightRow b)
    {
      var byTime = a.BeginSeconds.CompareTo(b.BeginSeconds);
      if (byTime != 0) return byTime;
      if (a.IsDivider != b.IsDivider) return a.IsDivider ? 1 : -1;
      return string.Compare(a.Name, b.Name, StringComparison.Ordinal);
    }

    /*
     * The status column: how the row ended, and who owned it when it did. A charm close says "dead, charmed"
     * because that is what it is — the raid finished that mob by taking it off the enemy list, and this column
     * is the only way the grid has of showing a death at all (agreed 2026-10: keep the charm as the REASON and
     * treat the row like the death it replaced, rather than inventing a third visual state).
     *
     * A row that merely stopped — an inactivity gap, or still open on a live capture — stays blank exactly as
     * before, and "charmed" alone is a charmed raid member's row: she is here because a charm put her on the enemy
     * side, which is not a death and must not look like one. A charmed MOB in that same state never reaches this
     * column at all — it is our pet, and CharmPetRows keeps pets off the list.
     */
    private static string StatusOf(DerivedFight fight)
      => fight.EndReason switch
      {
        DerivedFightEnd.Charmed => "dead, charmed",
        DerivedFightEnd.Released => "released",
        _ => fight.Dead ? "dead" : fight.CharmedOwned && !fight.RaidPet ? "charmed" : string.Empty,
      };
  }
}
