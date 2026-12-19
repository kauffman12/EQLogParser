using System.Reflection;

namespace EQLogParser.Wpf.Test;

[TestClass]
public sealed class RaidReportPreparationTest
{
  [TestMethod]
  public void FreezeRebindsTheClickToTheLatestProjectionOfTheSameSession()
  {
    var answers = (hp: 0L, damage: 0L, unknownFight: false, noProjection: false, wrongSession: false, disposed: false);
    Sta.Run(() =>
    {
      using var session = new DeriveEngine();
      var facts = new DamageFactTable(8);
      var timeline = new EntityTimeline();
      var time = (long)DateUtil.ToDotNetSeconds(new DateTime(2026, 1, 1));
      var attacker = facts.InternName("Raider");
      var target = facts.InternName("Boss");
      facts.AddFact(new DamageFact(0, time, attacker, target, 100, LabelTypes.Melee, 0, 0, DamageFactTable.NoSubtype));
      timeline.SetIdentity("Raider", IdentityKind.Player, RuleStrength.Certain, "test");
      timeline.SetIdentity("Boss", IdentityKind.Npc, RuleStrength.Certain, "test");
      var field = typeof(DeriveEngine).GetField("_meterSnapshot", BindingFlags.Instance | BindingFlags.NonPublic);
      Assert.IsNotNull(field);
      var clicked = Publish();
      var selection = new RaidReportSelection(clicked.SessionId, clicked.AllFights);

      facts.AddFact(new DamageFact(1, time + 1, attacker, target, 150, LabelTypes.Melee, 0, 0, DamageFactTable.NoSubtype));
      facts.AddFact(new DamageFact(2, time + 60, attacker, target, 500, LabelTypes.Melee, 0, 0, DamageFactTable.NoSubtype));
      var latest = Publish();

      var options = RaidReportOptions.Capture(0);
      var scope = session.PrepareReport(selection, options, default);
      var hp = scope?.Selected.Single().Hp ?? 0L;
      var damage = scope?.Input.Fights.Single().DamageBlocks.SelectMany(block => block.Actions)
        .OfType<DamageRecord>().Sum(hit => hit.Total) ?? 0L;
      var unknown = new RaidReportSelection(session.SessionId, [new DerivedFight { Name = "Unknown", BeginTime = time }]);
      var unknownFight = session.PrepareReport(unknown, options, default) is null;
      var other = new RaidReportSelection(session.SessionId + 1, clicked.AllFights);
      var wrongSession = session.PrepareReport(other, options, default) is null;
      field.SetValue(session, null);
      var noProjection = session.PrepareReport(selection, options, default) is null;
      field.SetValue(session, latest);
      session.Dispose();
      var disposed = session.PrepareReport(selection, options, default) is null;
      answers = (hp, damage, unknownFight, noProjection, wrongSession, disposed);

      DerivedSnapshot Publish()
      {
        var index = new FightFactIndex(timeline);
        var rows = FightProjection.Build(facts, timeline, index.OnFact);
        var snapshot = DerivedFightRows.Build(rows, timeline, facts.FactCount, facts, index);
        snapshot.SessionId = session.SessionId;
        field.SetValue(session, snapshot);
        return snapshot;
      }
    });

    Assert.AreEqual(250L, answers.hp, "the old selection uses the new projection's numbers, but not its new life");
    Assert.AreEqual(250L, answers.damage, "the board input also materialized from the new index");
    Assert.IsTrue(answers.unknownFight);
    Assert.IsTrue(answers.noProjection);
    Assert.IsTrue(answers.wrongSession);
    Assert.IsTrue(answers.disposed);
  }
}
