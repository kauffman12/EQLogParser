using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace EQLogParser
{

  internal class DataPoint
  {
    public long Avg { get; set; }
    public string Name { get; set; }
    public string PlayerName { get; set; }

    /// <summary>The board row this hit earns, as an identity rather than a display name or suffix.</summary>
    public DamageCreditId RowCredit { get; set; }
    public int ModifiersMask { get; set; }
    public long Total { get; set; }
    public string Type { get; set; }
    public long FightTotal { get; set; }
    public uint FightHits { get; set; }
    public uint FightCritHits { get; set; }
    public uint FightTcHits { get; set; }
    public long RollingTotal { get; set; }
    public long RollingDps { get; set; }
    public long CritsPerSecond { get; set; }
    public long TcPerSecond { get; set; }
    public long AttemptsPerSecond { get; set; }
    public long HitsPerSecond { get; set; }
    public long TotalPerSecond { get; set; }
    public long ValuePerSecond { get; set; }
    public double CritRate { get; set; }
    public double TcRate { get; set; }
    public double BeginTime { get; set; }
    public double CurrentTime { get; set; }
    public DateTime DateTime { get; set; }
  }


  internal class GenerateStatsOptions
  {
    public List<Fight> Npcs { get; } = [];
    public long MaxSeconds { get; set; } = -1;
    public long MinSeconds { get; set; } = -1;
    // Per invocation, reset by the builder wrapper. A caught failure is not an answer the summary gate can cache.
    internal bool BuildFailed { get; set; }
    internal ScopedBoardInputs Scope { get; init; }
    internal CancellationToken Stop { get; init; }
    public int DamageType { get; set; }
    public TimeRange AllRanges { get; set; }

    /*
     * Whether this build's walk keeps raw hit amounts for the HitFreqChart histograms (Attempt). True for every board a pane can
     * put a chart on - the chart asks its question of that build's rows later. The scoped builds (DerivedTotals: the overlay meter,
     * about once a second) set false: those rows reach a meter grid and nothing else, so every amount kept there is an append nobody
     * can ever ask about. Laziness law unchanged - this stops COLLECTING where no consumer exists, it does not count eagerly anywhere.
     */
    internal bool CollectHitTotals { get; set; } = true;

    /*
     * Whether a multi-fight board writes its encounter count as "C(10)" instead of "Combined (10)" in the title. A shape question,
     * not a number question: the meter's title bar shares one narrow row with total, DPS and seconds, so DerivedTotals.ForOverlay
     * asks for the shorthand and the summary panes leave this false and keep the whole word. The boards' export filename and every
     * title built off TargetTitle follow whatever the build was asked for.
     */
    internal bool ShorthandCombinedCount { get; set; }

    /*
     * Where the HEALING board reads its records from. Null means "the record store", which is what every caller
     * does today, and that is why this lives on the options rather than behind a builder overload — the healing
     * builder never looks at a Fight (it pulls GetAllHeals and windows it by time), so the the derivation cannot
     * hand it derived rows the way the damage and tanking boards get them. See HealSummarySource for what fills it.
     *
     * A NON-NULL EMPTY list means empty, not "fall back": a selection with no healing has to clear the board
     * instead of quietly going on showing last click's numbers from a store this path is meant to bypass.
     */
    public List<(double, HealRecord)> Heals { get; set; }

    /*
     * WHO asked for this build, in the caller's own words. StatsBuildTrace prints it on the build's log line and warns when it is
     * missing: a board can be produced from several doors (the derived fight selection, each summary pane's own time/damage-type
     * dials, a pane being shown or hidden, an open chart) and only one of them goes through the single-flight gate, so "the stats
     * built three times" is a sentence about doors. A label may carry whatever identifies the request — the announce reason, the
     * content stamp, the fight count — because a duplicate is only recognisable as one if the two lines can be compared.
     */
    public string Source { get; set; }

    // Capture that supplied these records; zero is a headless build without a capture.
    public int SessionId { get; set; }

    /*
     * The trace GROUP: one id shared by the builds of one request, so they are siblings rather than collisions (StatsBuildTrace
     * rule 2). MainWindow's fan-out issues one per selection and puts it on all three boards' options; every other door leaves it 0,
     * which means "this build stands alone" and is issued its own fresh group — i.e. today's warning behaviour, unchanged.
     */
    public int BuildGroup { get; set; }
  }


  internal class StatsGenerationEvent
  {
    public int SessionId { get; set; }
    public bool Limited { get; set; }
    public string Type { get; set; }
    public string State { get; set; }
    public CombinedStats CombinedStats { get; set; }
    public List<List<ActionGroup>> Groups { get; } = [];
    public int UniqueGroupCount { get; set; }
  }


  internal class FightTotalDamage
  {
    public long Damage { get; set; }
    public string PetOwner { get; set; }
    public double UpdateTime { get; set; }
    public double BeginTime { get; set; }
  }


  public class SpellDamageStats
  {
    internal uint Count { get; set; }

    /* Amounts on the 48-bit domain a hit carries: Total was unsigned and Max was 32 bits, which is how a wide amount
       would come back from a board as a wrapped number. Damage amounts are magnitudes, so signed long throughout. */
    internal long Total { get; set; }
    internal long Max { get; set; }
    internal string Spell { get; set; }
    internal string Caster { get; set; }
  }


  internal class CombinedStats
  {
    public string TargetTitle { get; set; }
    public string TimeTitle { get; set; }
    public string TotalTitle { get; set; }
    public string FullTitle { get; set; }
    public string ShortTitle { get; set; }
    public List<PlayerStats> StatsList { get; } = [];
    public List<PlayerStats> ExpandedStatsList { get; } = [];
    public PlayerStats RaidStats { get; init; }
    public Dictionary<string, string> PlayerClasses { get; init; }
    public List<string> UniqueClasses { get; } = [];
    public Dictionary<DamageCreditId, List<PlayerStats>> Children { get; } = [];
  }


  internal class DamageOverlayStats
  {
    public CombinedStats DamageStats { get; set; }
    public CombinedStats TankStats { get; set; }

    /*
     * Six-second rolling rates beside the stats they belong to. Overlay presentation only: no board, chart, ranking or Copy
     * Parse input reads them, and they carry no reference back into the worker's accounting. Null only from a producer with
     * no rolling lane — the meter publishes None beside null stats. docs/DesignNotes.md → "Six-second RDPS: per-life buckets
     * beside the meter's own amounts".
     */
    public MeterDirectionRates DamageRdps { get; set; }
    public MeterDirectionRates TankRdps { get; set; }
  }


  internal class StatsSummary
  {
    public string Title { get; set; }
    public string RankedPlayers { get; set; }
  }


  /*
   * The lookup index beside one sub-stat list (see StatsUtil.SubStatLookup). Internal, mutable and read by nothing but the
   * helper that owns it: `ByKey` mirrors the list's published `Key`, and `NoName` holds the row whose Key is null — the
   * record with no subtype, which the scan matched by null equality and a Dictionary cannot express.
   */
  internal sealed class SubStatIndex
  {
    internal Dictionary<string, PlayerSubStats> ByKey = [];
    internal PlayerSubStats NoName;

    /*
     * The rows this list already has, reachable by the (type, subtype) PAIR a caller holds, so the row's key string never gets
     * built again: `CreateRecordKey` concatenates for DD/DoT rows, which meant one new string per RECORD to find a row among the
     * dozens a player has. Both halves of the pair come from `Labels` constants or StringCache, so this is a second index over
     * the same answer rather than a different rule — and it can never disagree with ByKey, because every entry here was placed by
     * going through ByKey once (see StatsUtil.SubStatLookup). Empty until a list is asked twice for the same pair.
     */
    internal Dictionary<(string Type, string SubType), PlayerSubStats> ByPair;
  }

  internal class PlayerSubStats : Attempt
  {
    public long BestSec { get; set; }
    public long BestSecTemp { get; set; }
    public ushort Rank { get; set; }
    public string Name { get; set; }
    public string Type { get; set; }
    public double TotalSeconds { get; set; }

    // Active seconds within this row's coverage, measured from accepted records by BusyTimePolicy.
    public double BusySeconds { get; set; }

    public long Dps { get; set; }
    public long Sdps { get; set; }
    public long Pdps { get; set; }
    public long Extra { get; set; }
    public long Potential { get; set; }
    public int Resists { get; set; }
    public long Avg { get; set; }
    public long AvgCrit { get; set; }
    public long AvgLucky { get; set; }
    public long AvgNonTwincast { get; set; }
    public long AvgNonTwincastCrit { get; set; }
    public long AvgNonTwincastLucky { get; set; }
    public float CritRate { get; set; }
    public float DoubleBowRate { get; set; }
    public float ExtraRate { get; set; }
    public float FlurryRate { get; set; }
    public float MeleeAccRate { get; set; }
    public float MeleeHitRate { get; set; }
    public float LuckRate { get; set; }
    public float RampageRate { get; set; }
    public float RiposteRate { get; set; }
    public float TwincastRate { get; set; }
    public float ResistRate { get; set; }
    public float Percent { get; set; }
    public float PercentOfRaid { get; set; }
    public string Special { get; set; }
    public string ClassName { get; set; }
    public string Key { get; set; }
    public TimeRange Ranges { get; set; } = new();
    public TimeRange AllRanges { get; set; } = new();

    /*
     * The three published child lists keep `internal set` as a write guard, not for a consumer: nothing outside this assembly may swap a
     * published list out from under a reader. (It arrived with the detached-copy work of 2026-11 and stayed after that work was reverted —
     * the guard is worth its three keywords even with no copier.) The write law itself is unchanged and is enforced by how rows get made: every
     * row enters through SubStatOf / SubStat2Of / SubSubStatOf (grep `.SubStats.Add`), because a list added to behind its index
     * desynchronises the accelerator and mints a duplicate row for a key the board already has.
     */
    public List<PlayerSubStats> SubSubStats { get; internal set; } = [];

    // Accelerator for SubSubStats, handed to StatsUtil.SubStatLookup by ref. Nothing else reads it: the published order and
    // content stay the list's, and this class is the only door that adds to it (the per-record scan it replaced is the "why").
    internal SubStatIndex SubSubStatsIndex;

    /// <summary>This row's own sub-row for (subType, type), created on first sight and found in O(1) after that.</summary>
    internal PlayerSubStats SubSubStatOf(string subType, string type) => StatsUtil.SubStatLookup(ref SubSubStatsIndex, SubSubStats, subType, type);
  }


  internal class SubStatsBreakdown : PlayerSubStats
  {
    public List<PlayerSubStats> Children { get; set; } = [];
  }


  internal class PlayerStats : PlayerSubStats, System.ComponentModel.INotifyPropertyChanged
  {
    public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;

    protected void OnPropertyChanged([System.Runtime.CompilerServices.CallerMemberName] string name = null)
    {
      PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));
    }

    // `internal set` is the same write guard as on PlayerSubStats.SubSubStats: a board's dictionaries and lists are swapped only from
    // inside this assembly, and never by a view. The write law itself is unchanged.
        /*
         * Made on first touch, not per row: the builders WRITE these for exactly one row - the raid totals (StatsUtil's PopulateSpecials, resist and
         * death accumulation all name the raid stats) - and read them from that same row only. Every other PlayerStats this assembly makes used to
         * pre-allocate two ConcurrentDictionaries and a List of containers nothing would ever look at: megabytes of emptiness per rebuild on a board with
         * a few thousand mob names, paid by the overlay's scope builders every second. The ??= is safe ONLY because one builder thread writes the raid
         * row; two concurrent writers would lose the loser's CONTENTS, not just an allocation. Do not parallelise these writers.
         */
    public List<DeathEvent> Deaths { get => _deaths ??= []; internal set => _deaths = value; }
    public ConcurrentDictionary<string, string> Specials { get => _specials ??= new(); internal set => _specials = value; }
    public ConcurrentDictionary<string, ConcurrentDictionary<string, int>> ResistCounts { get => _resistCounts ??= new(); internal set => _resistCounts = value; }
    public List<PlayerSubStats> SubStats { get; internal set; } = [];
    public List<PlayerSubStats> SubStats2 { get; internal set; } = [];

    // Accelerators for the two published lists, handed to StatsUtil.SubStatLookup by ref and read by nothing else. They exist
    // because finding a player's spell row used to mean locking that player's list and scanning it with a string compare per
    // entry - on every record, so a raider with 60 keys paid up to 60 comparisons per swing.
    internal SubStatIndex SubStatsIndex;
    internal SubStatIndex SubStats2Index;

    /// <summary>This player's row for (subType, type) in the primary breakdown ("what spells did damage").</summary>
    internal PlayerSubStats SubStatOf(string subType, string type) => StatsUtil.SubStatLookup(ref SubStatsIndex, SubStats, subType, type);

    /// <summary>The same for the secondary breakdown (the healing board's "who healed me" view).</summary>
    internal PlayerSubStats SubStat2Of(string subType, string type) => StatsUtil.SubStatLookup(ref SubStats2Index, SubStats2, subType, type);

    /* Scratch for BusyTimePolicy: the seconds this row saw an accepted record in. Allocated on first mark, released by Apply before
       the row is published, because rows live on in CombinedStats and a retained set is a build's worth of heap per name. */
    internal HashSet<long> ActivityMarks;
    internal long LastMarkSec = long.MinValue;

    // Retained only on credited DPS rows for Group View. Written by the board walk, read only after publication.
    internal DamageSecondTotals DamageSeconds;

    public PlayerStats MoreStats { get; set; }
    public bool IsTopLevel { get; set; } = true;
    public string OrigName { get; set; }

    /// <summary>The board row this damage result earns, when the producer knows it. Empty means the row's own name is its identity.</summary>
    internal DamageCreditId CreditRow { get; set; }
    internal bool IsCombinedDamageRow => IsTopLevel && CreditRow.Kind == DamageCreditRowKind.OwnerCombined;
    public double MaxTime { get; set; }
    public double MinTime { get; set; }
    public double MaxBeginTime { get; set; }
    public double MinBeginTime { get; set; }

    private int _assignedGroup;
    public int AssignedGroup
    {
      get => _assignedGroup;
      set
      {
        if (_assignedGroup != value)
        {
          _assignedGroup = value;
          OnPropertyChanged();
        }
      }
    }

    private List<DeathEvent> _deaths;
    private ConcurrentDictionary<string, string> _specials;
    private ConcurrentDictionary<string, ConcurrentDictionary<string, int>> _resistCounts;

    // For Syncfusion TreeGrid expansion state preservation
    private bool _isExpanded;
    public bool IsExpanded
    {
      get => _isExpanded;
      set
      {
        if (_isExpanded != value)
        {
          _isExpanded = value;
          OnPropertyChanged();
        }
      }
    }

    // For identifying group header rows (used to hide ComboBox in Group View)
    private bool _isGroupHeader;
    public bool IsGroupHeader
    {
      get => _isGroupHeader;
      set
      {
        if (_isGroupHeader != value)
        {
          _isGroupHeader = value;
          OnPropertyChanged();
        }
      }
    }
  }

  /// <summary>
  /// Represents a group header entry in the DamageSummary group view.
  /// Self-contained with its own members, time segments, and children for the TreeGrid.
  /// </summary>

  internal class GroupEntry : PlayerStats
  {
    public int GroupId { get; set; }
    public List<PlayerStats> Members { get; set; } = [];
    public List<PlayerStats> Children { get; set; } = [];
  }

  internal class Fight : FullTimedAction, INotifyPropertyChanged
  {
    public event PropertyChangedEventHandler PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string name = null)
    {
      PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    private bool _searchResult;
    public bool IsSearchResult
    {
      get => _searchResult;
      set
      {
        _searchResult = value;
        OnPropertyChanged();
      }
    }

    public const string Breaktime = "Break Time";
    // keeping these 3 fields in this order for display
    public uint SortId { get; set; }
    public long DamageTotal { get; set; }
    public string Name { get; set; }
    public bool Dead { get; set; }
    public double BeginDamageTime { get; set; } = double.NaN;
    public double BeginTankingTime { get; set; } = double.NaN;
    public double LastDamageTime { get; set; } = double.NaN;
    public double LastTankingTime { get; set; } = double.NaN;
    public string BeginTimeString { get; set; }
    public long Id { get; set; }
    public int GroupId { get; set; }
    public bool IsInactivity { get; set; }
    public long TankTotal { get; set; }
    public long DamageHits { get; set; }
    public long TankHits { get; set; }
    public string TooltipText { get; set; }
    public ConcurrentDictionary<string, FightTotalDamage> PlayerDamageTotals { get; } = new();
    public ConcurrentDictionary<string, FightTotalDamage> PlayerTankTotals { get; } = new();
    public List<ActionGroup> DamageBlocks { get; } = [];
    public Dictionary<string, TimeSegment> DamageSegments { get; } = [];
    public Dictionary<string, Dictionary<string, TimeSegment>> DamageSubSegments { get; } = [];
    public Dictionary<string, TimeSegment> TankSegments { get; } = [];
    public Dictionary<string, Dictionary<string, TimeSegment>> TankSubSegments { get; } = [];
    public List<ActionGroup> TankingBlocks { get; } = [];
    public List<ActionGroup> TauntBlocks { get; } = [];
    public Dictionary<string, SpellDamageStats> DoTDamage { get; } = [];
    public Dictionary<string, SpellDamageStats> DdDamage { get; } = [];
    public Dictionary<string, SpellDamageStats> ProcDamage { get; } = [];
  }


}
