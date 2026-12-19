#nullable enable annotations

namespace EQLogParser;

[TestClass]
public sealed class PetOwnerSightingsTest
{
  private const long Start = 63912825600;
  private const string Pet = "Butters";
  private const string Owner = "Spothog";

  [TestInitialize]
  public void Setup()
  {
    PipelineHarness.EnsureDataStore();
    PlayerRegistry.Instance.Clear();
  }

  [TestCleanup]
  public void Cleanup() => PlayerRegistry.Instance.Clear();

  [TestMethod]
  [DataRow(EvidenceFact.EvPetGrowlHeal)]
  [DataRow(EvidenceFact.EvPetLeader)]
  public void RepeatedSameOwnerSightingsKeepTheProjectionContinuable(byte kind)
  {
    var facts = new DamageFactTable();
    var pet = facts.InternName(Pet);
    var boss = facts.InternName("A training dummy");
    facts.AddFact(new DamageFact(0, Start, pet, boss, 100, LabelTypes.Melee, 0, 0, DamageFactTable.NoSubtype));
    Add(facts, kind, Owner, Start);
    var state = new ClassificationState();
    var first = Classify(facts, state);
    var projection = new FightProjection.FightProjectionCache();
    projection.Project(facts, first);
    var index = projection.Index;

    // More than the timeline's bounded answer walk permits: repeated ticks must remain one ownership interval.
    for (var i = 1; i <= 128; i++) Add(facts, kind, Owner.ToUpperInvariant(), Start + i);
    facts.AddFact(new DamageFact(200, Start + 128, pet, boss, 200,
      LabelTypes.Melee, 0, 0, DamageFactTable.NoSubtype));
    var carried = Classify(facts, state);
    var fights = projection.Project(facts, carried);

    Assert.AreEqual(first.StateStamp(), carried.StateStamp(), "another tick supplies no new ownership boundary");
    Assert.AreEqual(first.AnswerStamp(), carried.AnswerStamp());
    Assert.IsTrue(projection.LastPassContinued, "unchanged ownership must not rebuild the captured fights");
    Assert.AreSame(index, projection.Index);
    Assert.AreEqual(300L, fights.Sum(fight => fight.DamageToOwner));
    Assert.AreEqual(Classify(facts).StateStamp(), carried.StateStamp(), "carried and fresh evidence agree");
  }

  [TestMethod]
  [DataRow(EvidenceFact.EvPetGrowlHeal)]
  [DataRow(EvidenceFact.EvPetLeader)]
  public void CoalescingKeepsTransfersAndAReturnToTheOriginalOwner(byte kind)
  {
    var minimal = new DamageFactTable();
    Add(minimal, kind, Owner, Start);
    Add(minimal, kind, "Otherowner", Start + 20);
    Add(minimal, kind, Owner, Start + 40);
    var expected = Classify(minimal);

    var facts = new DamageFactTable();
    Add(facts, kind, Owner, Start);
    Add(facts, kind, Owner.ToUpperInvariant(), Start + 10);
    Add(facts, kind, "Otherowner", Start + 20);
    Add(facts, kind, "OTHEROWNER", Start + 30);
    Add(facts, kind, Owner, Start + 40);
    Add(facts, kind, Owner, Start + 50);
    var state = new ClassificationState();
    Classify(facts, state);
    // Arrival order need not be log-time order; this old tick must not create another transfer.
    Add(facts, kind, Owner, Start + 15);
    var actual = Classify(facts, state);

    Assert.AreEqual(Owner, actual.OwnerOf(Pet, Start - 1));
    Assert.AreEqual(Owner, actual.OwnerOf(Pet, Start + 19));
    Assert.AreEqual("Otherowner", actual.OwnerOf(Pet, Start + 20));
    Assert.AreEqual("Otherowner", actual.OwnerOf(Pet, Start + 39));
    Assert.AreEqual(Owner, actual.OwnerOf(Pet, Start + 40));
    Assert.AreEqual(Owner, actual.OwnerOf(Pet, double.MaxValue));
    Assert.AreEqual(expected.StateStamp(), actual.StateStamp(), "only owner changes belong in the timeline");
    Assert.AreEqual(Classify(facts).StateStamp(), actual.StateStamp());
  }

  [TestMethod]
  [DataRow(EvidenceFact.EvPetGrowlHeal)]
  [DataRow(EvidenceFact.EvPetLeader)]
  public void SameSecondTransfersKeepTheLastNamedOwner(byte kind)
  {
    var facts = new DamageFactTable();
    Add(facts, kind, Owner, Start);
    Add(facts, kind, "Otherowner", Start + 10);
    Add(facts, kind, "OTHEROWNER", Start + 10);
    Add(facts, kind, "Finalowner", Start + 10);
    Add(facts, kind, "FINALOWNER", Start + 10);
    var timeline = Classify(facts);

    Assert.AreEqual(Owner, timeline.OwnerOf(Pet, Start + 9));
    Assert.AreEqual("Finalowner", timeline.OwnerOf(Pet, Start + 10));
    Assert.AreEqual("Finalowner", timeline.LatestOwnerOf(Pet));
  }

  [TestMethod]
  public void AnUnusableLeaderOwnerStillInterruptsTheNamedPair()
  {
    var facts = new DamageFactTable();
    Add(facts, EvidenceFact.EvPetLeader, Owner, Start);
    Add(facts, EvidenceFact.EvPetLeader, "Firstowner, Otherowner", Start + 10);
    Add(facts, EvidenceFact.EvPetLeader, "Firstowner, Otherowner", Start + 15);
    Add(facts, EvidenceFact.EvPetLeader, Owner, Start + 20);
    var timeline = Classify(facts);

    Assert.AreEqual(Owner, timeline.OwnerOf(Pet, Start + 9));
    Assert.IsNull(timeline.OwnerOf(Pet, Start + 10));
    Assert.IsNull(timeline.OwnerOf(Pet, Start + 19));
    Assert.AreEqual(Owner, timeline.OwnerOf(Pet, Start + 20));
  }

  private static void Add(DamageFactTable facts, byte kind, string owner, long time) => facts.AddEvidence(
    new EvidenceFact(facts.EvidenceCount + 1, time, facts.InternName(Pet), kind, facts.InternAux(owner)));

  private static EntityTimeline Classify(DamageFactTable facts, ClassificationState? state = null)
  {
    var timeline = new EntityTimeline();
    timeline.SetIdentity("A training dummy", IdentityKind.Npc, RuleStrength.Certain, "test");
    ClassificationRules.Apply(facts, timeline, state: state);
    return timeline;
  }
}
