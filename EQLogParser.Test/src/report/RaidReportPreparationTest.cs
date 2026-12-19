namespace EQLogParser;

[TestClass]
public sealed class RaidReportPreparationTest
{
  [TestMethod]
  public void LaterProjectionAndSameSecondAppendsCannotEnterTheFrozenReport()
  {
    const long start = 63912825600;
    PipelineHarness.EnsureDataStore();
    var store = RecordsStore.Instance;
    store.Clear(false);
    var registry = PlayerRegistry.Instance;
    registry.Clear();
    var validator = CombatRecordLookup.IsValidClassName;
    try
    {
      CombatRecordLookup.IsValidClassName = name => name is "Wizard" or "Cleric";
      registry.SetActivePlayerClass("Alice", "Wizard", 1, start);
      var facts = new DamageFactTable();
      var heals = new HealFactTable(facts);
      var alice = facts.InternName("Alice");
      var boss = facts.InternName("A training dummy");
      var timeline = new EntityTimeline();
      timeline.SetIdentity("Alice", IdentityKind.Player, RuleStrength.Certain, "test");
      timeline.SetIdentity("A training dummy", IdentityKind.Npc, RuleStrength.Certain, "test");
      timeline.Freeze();
      var projection = new FightProjection.FightProjectionCache();
      Hit(1, start, alice, boss, 100);
      Hit(2, start, boss, alice, 25);
      Heal(3, start, 10);
      var spell = new SpellData { Name = "Test Ward", NameAbbrv = "Test Ward" };
      var cast = new SpellCast { Caster = "Alice", SpellData = spell };
      store.Add(cast, start);
      store.Add(new ReceivedSpell { Receiver = "Alice", SpellData = spell }, start);
      store.Add(new DeathRecord { Killed = "Alice", Message = "Alice was slain." }, start);
      var selected = projection.Project(facts, timeline);
      var preparation = new RaidReportPreparation(selected, selected, projection.Index, facts, heals, timeline,
        RaidReportOptions.Capture(0), default);

      Hit(4, start, alice, boss, 200);
      Hit(5, start, boss, alice, 50);
      Hit(6, start + 1, alice, boss, 400);
      Heal(7, start, 20);
      Heal(8, start - 1, 40);
      var latest = projection.Project(facts, timeline);
      Assert.IsTrue(projection.LastPassContinued);
      Assert.AreEqual((double)start + 1, latest.Single().LastTime);
      registry.SetActivePlayerClass("Alice", "Cleric", 1, start);
      store.MarkInterrupted(cast);
      store.Clear(false);
      Assert.ThrowsExactly<OperationCanceledException>(() => preparation.Materialize(new CancellationToken(true)));

      var scope = preparation.Materialize(default);
      var report = RaidReportBuilder.Build(new RaidReportRequest(scope))!;
      Assert.AreEqual((double)start, scope.Input.Fights.Single().LastTime);
      Assert.AreEqual((double)start, report.ToTime);
      Assert.AreEqual(100L, report.Damage.GrandTotal);
      Assert.AreEqual(25L, report.Tanking.GrandTotal);
      Assert.AreEqual(10L, report.Healing.GrandTotal);
      Assert.AreEqual("Wizard", report.Damage.Rows.Single().ClassName);
      Assert.AreEqual(1L, report.SpellClasses.Single().CastTotal);
      var context = report.Deaths.Single().Activity;
      CollectionAssert.AreEqual(new[] { RaidDeathEventType.Damage, RaidDeathEventType.Healing, RaidDeathEventType.Spell },
        context.Select(entry => entry.Type).ToArray());
      Assert.AreEqual(10L, context[1].Amount);
      Assert.AreEqual("Test Ward", context[2].Detail);

      void Hit(int seq, long time, int attacker, int defender, long amount) => facts.AddFact(
        new DamageFact(seq, time, attacker, defender, amount, LabelTypes.Melee, 0, 0, DamageFactTable.NoSubtype));
      void Heal(int seq, long time, long amount) => heals.AddHeal(
        new HealFact(seq, time, alice, alice, amount, 0, LabelTypes.Heal, 0, 0, HealFact.NoSpell));
    }
    finally
    {
      CombatRecordLookup.IsValidClassName = validator;
      registry.Clear();
      store.Clear(false);
    }
  }
}
