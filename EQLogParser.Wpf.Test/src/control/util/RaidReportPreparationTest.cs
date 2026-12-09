using System.Reflection;

namespace EQLogParser.Wpf.Test;

[TestClass]
public sealed class RaidReportPreparationTest
{
  [TestMethod]
  public void OnlyTheCurrentSessionCanFreezeItsPublishedSelection()
  {
    var answers = (accepted: false, unknownFight: false, old: false, disposed: false);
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
      var index = new FightFactIndex(timeline);
      var rows = FightProjection.Build(facts, timeline, index.OnFact);
      var snapshot = DerivedFightRows.Build(rows, timeline, 1, facts, index);
      snapshot.SessionId = session.SessionId;
      var field = typeof(DeriveEngine).GetField("_meterSnapshot", BindingFlags.Instance | BindingFlags.NonPublic);
      Assert.IsNotNull(field);
      field.SetValue(session, snapshot);

      var options = RaidReportOptions.Capture(0);
      var unknownFight = session.PrepareReport(snapshot, [new DerivedFight()], options, default) is null;
      var accepted = session.PrepareReport(snapshot, rows, options, default)?.Selected.Count == 1;
      field.SetValue(session, null);
      var old = session.PrepareReport(snapshot, rows, options, default) is null;
      field.SetValue(session, snapshot);
      session.Dispose();
      var disposed = session.PrepareReport(snapshot, rows, options, default) is null;
      answers = (accepted, unknownFight, old, disposed);
    });

    Assert.IsTrue(answers.accepted);
    Assert.IsTrue(answers.unknownFight);
    Assert.IsTrue(answers.old);
    Assert.IsTrue(answers.disposed);
  }
}
