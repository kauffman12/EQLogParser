namespace EQLogParser;

[TestClass]
public sealed class EntityOwnerLookupTest
{
  [TestMethod]
  public void TheLatestOwnerIsTheOpenEndedPairWithoutChangingTimedIntervalEdges()
  {
    var timeline = new EntityTimeline();
    timeline.AddAffiliation(AffiliationKind.PetOfPlayer, "Fluffy", double.NegativeInfinity, 10,
      ClassificationRules.PetGrowlStrength, "R5-growl:Firstowner", "Firstowner");
    timeline.AddAffiliation(AffiliationKind.PetOfPlayer, "Fluffy", 10, double.PositiveInfinity,
      ClassificationRules.PetGrowlStrength, "R5-growl:Lastowner", "Lastowner");
    timeline.Freeze();

    Assert.AreEqual("Firstowner", timeline.OwnerOf("Fluffy", 9));
    Assert.AreEqual("Lastowner", timeline.OwnerOf("Fluffy", 10));
    Assert.AreEqual("Lastowner", timeline.LatestOwnerOf("fluffy"));
    Assert.IsNull(timeline.OwnerOf("Fluffy", double.PositiveInfinity), "timed intervals keep their exclusive upper edge");
  }

  [TestMethod]
  public void TheLatestLookupDoesNotResurrectAnExpiredCharmOwner()
  {
    var timeline = new EntityTimeline();
    timeline.AddAffiliation(AffiliationKind.Friendly, "A wolf", 0, 10,
      RuleStrength.Certain, "R9-charm", "Charmer");

    Assert.AreEqual("Charmer", timeline.OwnerOf("A wolf", 9));
    Assert.IsNull(timeline.OwnerOf("A wolf", 10));
    Assert.IsNull(timeline.LatestOwnerOf("A wolf"));
    Assert.IsNull(timeline.LatestOwnerOf("Unknown"));
  }

  [TestMethod]
  public void AnOpenOwnerlessCharmStillSuppressesOnlyRememberedOwnership()
  {
    var timeline = new EntityTimeline();
    timeline.AddAffiliation(AffiliationKind.PetOfPlayer, "A wolf", double.NegativeInfinity, double.PositiveInfinity,
      RuleStrength.Strong, RegistrySeed.PetMappingSourcePrefix + "Savedowner", "Savedowner");
    timeline.AddAffiliation(AffiliationKind.Friendly, "A wolf", 10, double.PositiveInfinity,
      RuleStrength.Certain, "R9-charm");
    Assert.IsNull(timeline.LatestOwnerOf("A wolf"));

    timeline.AddAffiliation(AffiliationKind.PetOfPlayer, "A wolf", double.NegativeInfinity, double.PositiveInfinity,
      RuleStrength.Manual, "Manual:Chosenowner", "Chosenowner");
    Assert.AreEqual("Chosenowner", timeline.LatestOwnerOf("A wolf"));
  }
}
