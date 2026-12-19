namespace EQLogParser
{
  /* Traces an unknown-spell cast through the real spell count pipeline (RecordsStore -> QuerySpells -> GetSpellCounts),
   * the same path SpellCountTable consumes. Unknown spells are what a spin-off client like EverQuest Legends produces:
   * the cast line parses, but the name is not in the bundled spell data, so the record carries an IsUnknown stub.
   * These tests pin where such casts do and do not survive that pipeline.
   *
   * Needs the real EQDataStore (for the unknown-spell registry), whose data files live next to the test binary, so it
   * sets the process-wide CWD and must not run concurrently with other test classes. */
  [DoNotParallelize]
  [TestClass]
  public sealed class SpellCountBuilderTest
  {
    private EQDataStore? _dataStore;

    [TestInitialize]
    public void Setup()
    {
      Environment.CurrentDirectory = AppDomain.CurrentDomain.BaseDirectory;

      _dataStore = PipelineHarness.SharedDataStore();

      RecordsStore.Instance.Clear();
      PlayerRegistry.Instance.Clear();
    }

    [TestCleanup]
    public void Cleanup()
    {
      RecordsStore.Instance.Clear();
      PlayerRegistry.Instance.Clear();
      _dataStore = null;
    }

    /// <summary>One fight over [0, last] with a single damage hit, so the builder has a real combat segment.</summary>
    private static Fight MakeFight(string player, double last)
    {
      var hit = new DamageRecord { Attacker = player, Defender = "TargetNpc", Total = 1000, Type = "damage" };
      var group = new ActionGroup { BeginTime = 1 };
      group.Actions.Add(hit);

      return new Fight
      {
        Id = 1,
        Name = "Gek",
        BeginDamageTime = 0,
        LastDamageTime = last,
        DamageBlocks = { group }
      };
    }

    private static PlayerStats BuildRaidStats(string player)
    {
      var fight = MakeFight(player, 60);
      var options = new GenerateStatsOptions { AllRanges = new TimeRange() };
      options.AllRanges.Add(new TimeSegment(0, 60));
      options.Npcs.Add(fight);

      DamageStatsBuilder.Instance.BuildTotalStats(options);
      return DamageStatsBuilder.Instance.GetLastStats()?.CombinedStats?.RaidStats
        ?? throw new InvalidOperationException("damage stats did not build");
    }

    private static string UnknownSpellName()
    {
      var name = $"Legends Test Spell {Guid.NewGuid():N}";
      // the whole point: this is not in the bundled spell data
      Assert.IsNull(EQDataStore.Instance.GetSpellByName(name));
      return name;
    }

    [TestMethod]
    public void GetSpellCounts_UnknownCastDuringFight_IsCountedLikeAnyOtherSpell()
    {
      var player = "LegendsCaster";
      var spellName = UnknownSpellName();
      var unknown = EQDataStore.Instance.AddUnknownSpell(spellName);
      Assert.IsTrue(unknown.IsUnknown);

      RecordsStore.Instance.Add(new SpellCast { Caster = player, Spell = spellName, SpellData = unknown }, 5);

      var counts = SpellCountBuilder.GetSpellCounts([player], BuildRaidStats(player));

      Assert.IsTrue(counts.PlayerCastCounts.TryGetValue(player, out var byPlayer),
        "expected cast counts for the player");
      Assert.AreEqual(1u, byPlayer[spellName]);
      Assert.IsTrue(counts.UniqueSpells.ContainsKey(spellName));
      Assert.AreEqual(1u, counts.MaxCastCounts[spellName]);
    }

    /* The count table only looks inside combat segments (plus BuffOffset/HalfOffset). A cast that never lands in one
     * is invisible to the table no matter how many times it happens - the first place an unknown spell goes missing. */
    [TestMethod]
    public void GetSpellCounts_UnknownCastFarOutsideEveryFight_IsNotCounted()
    {
      var player = "LegendsCaster";
      var spellName = UnknownSpellName();
      var unknown = EQDataStore.Instance.AddUnknownSpell(spellName);

      RecordsStore.Instance.Add(new SpellCast { Caster = player, Spell = spellName, SpellData = unknown }, 500);

      var counts = SpellCountBuilder.GetSpellCounts([player], BuildRaidStats(player));

      Assert.IsFalse(counts.PlayerCastCounts.TryGetValue(player, out var byPlayer) && byPlayer.ContainsKey(spellName),
        "a cast five minutes outside every fight must not reach the count table");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void NpcFightCountsOnlyItsNamedCastsAndReceivedSpells(bool slain)
    {
      const string npc = "A mechanized tidebot";
      const string cast = "Reckoning";
      var fight = new DerivedFight
      {
        Name = npc, BeginTime = 100, LastTime = slain ? 101 : 103, DeathTime = slain ? 103 : double.NaN
      };
      Parse($"{npc} begins casting {cast}.", 99);
      Parse($"{npc.ToLowerInvariant()} begins casting {cast}.", 100);
      Parse("Testcaster begins casting Augmentation.", 100);
      Parse($"{npc} begins casting {cast}.", 101);
      Parse($"{npc.ToLowerInvariant()}'s {cast} spell is interrupted.", 102);
      Parse($"{npc}'s body pulses with energy.", 103);
      Parse("A different tidebot's body pulses with energy.", 103);
      var augmentation = EQDataStore.Instance.GetSpellByName("Augmentation");
      RecordsStore.Instance.Add(new ReceivedSpell { Receiver = npc, SpellData = augmentation, IsWearOff = true }, 103);
      Parse($"{npc} begins casting {cast}.", 104);
      Parse($"{npc}'s body pulses with energy.", 104);

      var (counts, begin, end) = SpellCountBuilder.GetNpcFightCounts(fight);
      Assert.AreEqual(100d, begin);
      Assert.AreEqual(103d, end);
      CollectionAssert.AreEqual(new[] { npc }, counts.UniquePlayers.Keys.ToArray());
      Assert.AreEqual(1u, counts.PlayerCastCounts[npc].Values.Single(), "only the cast not marked interrupted counts here");
      Assert.AreEqual(1u, counts.PlayerInterruptedCounts[npc][cast]);
      Assert.AreEqual(1u, counts.PlayerReceivedCounts[npc][augmentation.Id], "count the landing, not its cast or wear-off");

      static void Parse(string action, double time) => CastLineParser.Process(new LineData { Action = action, BeginTime = time });
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void SameSecondInterruptionsBelongToTheMostRecentCast(bool self)
    {
      const double time = FixtureTime.Base;
      const string spell = "Reckoning";
      var caster = self ? "Testcaster" : "A mechanized tidebot";
      var cast = self ? $"You begin casting {spell}." : $"{caster} begins casting {spell}.";
      var interrupt = self ? $"Your {spell} spell is interrupted." : $"{caster}'s {spell} spell is interrupted.";
      var previousPlayer = ConfigUtil.PlayerName;
      ConfigUtil.PlayerName = "Testcaster";
      try
      {
        Parse(cast);
        Parse(interrupt);
        Parse(cast);
        Parse(interrupt);
        // A completion after the interrupted attempts must not acquire either interrupt.
        Parse(cast);

        var recorded = RecordsStore.Instance.GetSpellsDuring(time, time).Select(entry => entry.Item2)
          .OfType<SpellCast>().Select(entry => entry.Interrupted).ToArray();
        CollectionAssert.AreEqual(new[] { true, true, false }, recorded);
        var fight = new DerivedFight { Name = caster, BeginTime = time, LastTime = time };
        var (counts, _, _) = SpellCountBuilder.GetNpcFightCounts(fight);
        Assert.AreEqual(1u, counts.PlayerCastCounts[caster].Values.Single());
        Assert.AreEqual(2u, counts.PlayerInterruptedCounts[caster][spell]);
      }
      finally
      {
        ConfigUtil.PlayerName = previousPlayer;
      }

      static void Parse(string action) => Assert.IsTrue(CastLineParser.Process(new LineData { Action = action, BeginTime = time }));
    }

    [TestMethod]
    public void ConcurrentNpcInterruptionsConsumeSameSecondAttemptsButNotAnOlderCast()
    {
      const double time = FixtureTime.Base;
      const string caster = "A mechanized tidebot";
      const string spell = "Reckoning";
      var cast = $"{caster} begins casting {spell}.";
      var interrupt = $"{caster}'s {spell} spell is interrupted.";
      Parse(cast, time - 1);
      Parse(cast, time);
      Parse(cast, time);
      Parse(interrupt, time + 1);
      Parse(interrupt, time + 1);
      Parse(interrupt, time + 1);

      var recorded = RecordsStore.Instance.GetSpellsDuring(time - 1, time + 1).Select(entry => entry.Item2)
        .OfType<SpellCast>().Select(entry => entry.Interrupted).ToArray();
      CollectionAssert.AreEqual(new[] { false, true, true }, recorded);
      var fight = new DerivedFight { Name = caster, BeginTime = time, LastTime = time + 1 };
      var (counts, _, _) = SpellCountBuilder.GetNpcFightCounts(fight);
      var id = counts.PlayerCastCounts[caster].Keys.Single();
      Assert.AreEqual(0u, counts.PlayerCastCounts[caster][id]);
      Assert.AreEqual(0u, counts.MaxCastCounts[id]);
      Assert.AreEqual(2u, counts.PlayerInterruptedCounts[caster][spell]);
      Assert.IsTrue(SpellCountBuilder.PassesFrequency(counts, id, caster, false, 0, includeInterruptedOnly: true));
      Assert.IsFalse(SpellCountBuilder.PassesFrequency(counts, id, caster, false, 1, includeInterruptedOnly: true));
      Assert.IsFalse(SpellCountBuilder.PassesFrequency(counts, id, caster, false, 0, includeInterruptedOnly: false));
      Assert.IsFalse(SpellCountBuilder.PassesFrequency(counts, id, caster, true, 0, includeInterruptedOnly: true));

      static void Parse(string action, double second) =>
        Assert.IsTrue(CastLineParser.Process(new LineData { Action = action, BeginTime = second }));
    }

    [TestMethod]
    public void DuplicateLocalNoticeDoesNotCancelAnotherCastInTheSameSecond()
    {
      const double time = FixtureTime.Base;
      var previousPlayer = ConfigUtil.PlayerName;
      ConfigUtil.PlayerName = "Testcaster";
      try
      {
        Parse("You begin casting Reckoning.");
        Parse("You begin casting Reckoning.");
        Parse("Your Reckoning spell is interrupted.");
        Parse("Your Reckoning spell is interrupted.");
        var casts = RecordsStore.Instance.GetSpellsDuring(time, time).Select(entry => entry.Item2).OfType<SpellCast>();
        CollectionAssert.AreEqual(new[] { false, true }, casts.Select(cast => cast.Interrupted).ToArray());
      }
      finally
      {
        ConfigUtil.PlayerName = previousPlayer;
      }

      static void Parse(string action) => Assert.IsTrue(CastLineParser.Process(new LineData { Action = action, BeginTime = time }));
    }

    /* Interrupted casts add zero to the per-player count, and the table's default 'Any Frequency' filter is
     * maxCounts > 0 - so a spell whose casts were all interrupted never shows, which is easy to mistake for 'unknown
     * spells don't appear'. Pinned here because it applies to unknown spells exactly like known ones. */
    [TestMethod]
    public void GetSpellCounts_UnknownCastOnlyInterrupted_HasZeroMaxCount()
    {
      var player = "LegendsCaster";
      var spellName = UnknownSpellName();
      var unknown = EQDataStore.Instance.AddUnknownSpell(spellName);

      var cast = new SpellCast { Caster = player, Spell = spellName, SpellData = unknown, Interrupted = true };
      RecordsStore.Instance.Add(cast, 5);

      var counts = SpellCountBuilder.GetSpellCounts([player], BuildRaidStats(player));

      Assert.IsTrue(counts.MaxCastCounts.TryGetValue(spellName, out var max), "expected the spell in the count maps");
      Assert.AreEqual(0u, max, "interrupted casts must not count, which keeps them under the Any Frequency floor");
    }
  }
}
