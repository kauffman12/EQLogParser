using System.IO;

namespace EQLogParser;

[TestClass]
public sealed class PetGrowlHealTest
{
  private const string Pet = "Butters";
  private const string Owner = "Spothog";
  private const string PetGrowl = "Growl of the Panther XIV Beza";
  private const string GrowlLine = $"{Owner} healed {Pet} over time for 17379 hit points by {PetGrowl}.";

  [TestMethod]
  [DataRow(PetGrowl)]
  [DataRow("Growl of the Clouded Leopard III")]
  [DataRow("Growl of Yasil II")]
  public void AVerifiedGrowlNamesTheWarderAndItsOwnerDespiteAnNpcFrame(string spell)
  {
    var run = Run($"Targeted (NPC): {Pet}", $"{Pet} slashes an ice lion for 100 points of damage.",
      $"{Owner} healed {Pet} over time for 17379 hit points by {spell}.");
    var proof = run.Facts.Evidence.ToArray().Single(e => e.Kind == EvidenceFact.EvPetGrowlHeal);
    Assert.AreEqual(Pet, run.Facts.NameOf(proof.NameIdx));
    Assert.AreEqual(Owner, run.Facts.AuxOf(proof.AuxIdx));

    ClassificationRules.Apply(run.Facts, run.Timeline, run.HealFacts);
    Assert.AreEqual(IdentityKind.Pet, run.Timeline.IdentityWithSource(Pet, out var reason));
    Assert.AreEqual($"R5-growl:{Owner}", reason);
    Assert.AreEqual(Owner, run.Timeline.OwnerOf(Pet, proof.TimeS - 1));
    var previousLookup = IdentityLookup.LiveOwner;
    try
    {
      IdentityLookup.LiveOwner = run.Timeline.LatestOwnerOf;
      Assert.AreEqual(Owner, IdentityLookup.OwnerOf(Pet), "live consumers need the captured pair, not a registry copy");
    }
    finally
    {
      IdentityLookup.LiveOwner = previousLookup;
    }
    var census = ClassificationReport.Build(run.Timeline, run.Facts, run.HealFacts, null, PlayerRegistry.Instance);
    Assert.AreEqual(Owner, census.Rows.Single(row => row.Name == Pet).PetOwner);
    Assert.AreEqual("Healed by Spothog's Growl", IdentityVocabulary.ProofText(reason, IdentityKind.Pet));

    var index = new FightFactIndex(run.Timeline);
    var fights = FightProjection.Build(run.Facts, run.Timeline, index.OnFact);
    var board = DerivedTotals.ForOverlay(fights, index, run.Facts, double.NegativeInfinity, double.PositiveInfinity);
    Assert.IsNotNull(board?.DamageStats);
    var credited = board.DamageStats.StatsList.Single();
    Assert.AreEqual($"{Owner} +Pets", credited.Name);
    Assert.AreEqual(100L, credited.Total, "the pet's pre-Growl damage follows the captured owner");

    Assert.AreEqual(1, run.HealFacts.HealCount);
    var heal = run.HealFacts.At(0);
    Assert.AreEqual(17379L, heal.Total);
    Assert.AreEqual(Owner, run.HealFacts.NameOf(heal.HealerIdx));
    Assert.AreEqual(Pet, run.HealFacts.NameOf(heal.HealedIdx));
    Assert.AreEqual(spell, run.HealFacts.SpellOf(heal.SubIdx));
    Assert.IsNull(PlayerRegistry.Instance.GetPlayerFromPet(Pet), "the capture owns this evidence, not the registry");
  }

  [TestMethod]
  [DataRow("himself", "Growl of the Panther XIV Beza")]
  [DataRow("SPOTHOG", "Growl of the Panther XIV Beza")]
  [DataRow(Pet, "Growl of the Panther XIV Rk. II")]
  [DataRow(Pet, "Growl of the Clouded Leopard")]
  [DataRow(Pet, "Growl of the Panther XIV Beza II")]
  [DataRow(Pet, "Growl of the Beast")]
  [DataRow(Pet, "Insolent Agitation VII Beza")]
  public void OtherHealsDoNotReportAnOwner(string healed, string spell)
  {
    var run = Run($"{Owner} healed {healed} over time for 17379 hit points by {spell}.");
    Assert.AreEqual(1, run.HealFacts.HealCount, "the ownership check must not drop an otherwise valid heal");
    Assert.IsFalse(run.Facts.Evidence.ToArray().Any(e => e.Kind == EvidenceFact.EvPetGrowlHeal));
  }

  [TestMethod]
  public void APassiveGrowlDoesNotReportAnOwner()
  {
    var run = Run("Glitched has been healed over time for 961 hit points by Growl of the Sabretooth III.");
    Assert.IsFalse(run.Facts.Evidence.ToArray().Any(e => e.Kind == EvidenceFact.EvPetGrowlHeal));
  }

  [TestMethod]
  public void LaterPlayerProofRetractsAGrowlClaimOnTheCarriedPass()
  {
    var run = Run(GrowlLine);
    var state = new ClassificationState();
    ClassificationRules.Apply(run.Facts, run.Timeline, run.HealFacts, state);
    Assert.AreEqual(IdentityKind.Pet, run.Timeline.Identity(Pet));
    var proof = run.Facts.Evidence.ToArray().Single(e => e.Kind == EvidenceFact.EvPetGrowlHeal);
    run.Facts.AddEvidence(new EvidenceFact(proof.Seq + 1, proof.TimeS + 1, proof.NameIdx, EvidenceFact.EvTargetedPlayer));

    var carried = new EntityTimeline();
    ClassificationRules.Apply(run.Facts, carried, run.HealFacts, state);
    Assert.AreEqual(IdentityKind.Player, carried.Identity(Pet));
    Assert.IsNull(carried.OwnerOf(Pet, proof.TimeS + 1));
  }

  [TestMethod]
  public void TheMercTableAndNamedLeaderOutrankGrowlEvidence()
  {
    const string merc = "Candlefolk Mender";
    var run = Run($"{Owner} healed {merc} over time for 17379 hit points by {PetGrowl}.",
      $"{Pet} says, 'My leader is Otherowner.'", GrowlLine);
    ClassificationRules.Apply(run.Facts, run.Timeline, run.HealFacts);

    Assert.AreEqual(IdentityKind.Merc, run.Timeline.Identity(merc));
    Assert.IsNull(run.Timeline.OwnerOf(merc, double.MaxValue));
    Assert.AreEqual("Otherowner", run.Timeline.OwnerOf(Pet, double.MaxValue));
  }

  private static PipelineHarness.DeriveRunResult Run(params string[] lines)
  {
    var log = Path.GetTempFileName();
    try
    {
      File.WriteAllLines(log, lines.Select((line, i) => $"[Sun Dec 13 19:40:{i:00} 2026] {line}"));
      return PipelineHarness.RunFileDerived(log);
    }
    finally
    {
      File.Delete(log);
    }
  }
}
