using System.Reflection;

#nullable enable annotations

namespace EQLogParser.Wpf.Test;

[TestClass]
public sealed class LiveOwnerLookupTest
{
  [TestMethod]
  public void TheEnginePublishesCapturedOwnershipWithoutARegistryMapping()
  {
    string? owner = null;
    string? expired = null;
    var disconnected = false;
    Sta.Run(() =>
    {
      PlayerRegistry.Instance.Clear();
      try
      {
        using var session = new DeriveEngine();
        var timeline = new EntityTimeline();
        timeline.AddAffiliation(AffiliationKind.PetOfPlayer, "Butters", double.NegativeInfinity, 10,
          ClassificationRules.PetGrowlStrength, "R5-growl:Firstowner", "Firstowner");
        timeline.AddAffiliation(AffiliationKind.PetOfPlayer, "Butters", 10, double.PositiveInfinity,
          ClassificationRules.PetGrowlStrength, "R5-growl:Spothog", "Spothog");
        timeline.AddAffiliation(AffiliationKind.Friendly, "A wolf", 0, 10,
          RuleStrength.Certain, "R9-charm", "Charmer");
        timeline.Freeze();
        var field = typeof(DeriveEngine).GetField("_carriedTimeline", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(field);
        field.SetValue(session, timeline);
        session.Start();

        owner = IdentityLookup.OwnerOf("Butters");
        expired = IdentityLookup.OwnerOf("A wolf");
        Assert.IsNull(PlayerRegistry.Instance.GetPlayerFromPet("Butters"));
        session.Dispose();
        disconnected = IdentityLookup.LiveOwner is null;
      }
      finally
      {
        PlayerRegistry.Instance.Clear();
      }
    });

    Assert.AreEqual("Spothog", owner, "the engine must not query the exclusive infinity endpoint");
    Assert.IsNull(expired, "a past charmer is not the open-ended owner");
    Assert.IsTrue(disconnected, "closing the capture disconnects its ownership lookup");
  }
}
