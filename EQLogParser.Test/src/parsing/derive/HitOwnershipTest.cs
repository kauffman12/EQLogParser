namespace EQLogParser;

[TestClass]
public sealed class HitOwnershipTest
{
  [TestMethod]
  public void TimedAnswersKeepNoOwnerSeparateFromMissingEvidence()
  {
    Assert.AreEqual(HitOwnershipState.Owned, HitOwnership.FromTimed("Alice", resolved: true).State);
    Assert.AreEqual(HitOwnershipState.KnownUnowned, HitOwnership.FromTimed(null, resolved: true).State);
    Assert.AreEqual(HitOwnershipState.KnownUnowned, HitOwnership.FromTimed(Labels.Unassigned, resolved: true).State);
    Assert.AreEqual(HitOwnershipState.Unresolved, HitOwnership.FromTimed("Alice", resolved: false).State);
    Assert.AreEqual(HitOwnershipState.Unresolved, HitOwnership.FromTimed(null, resolved: false).State);
  }

  [TestMethod]
  public void AMissingResolvedFlagDoesNotMakeAnInlineNameEvidence()
  {
    var record = new DamageRecord { Attacker = "Fluffy", AttackerOwner = "Alice", AttackerOwnerResolved = false };
    Assert.AreEqual(HitOwnershipState.Unresolved, HitOwnership.FromRecord(record).State);
    Assert.IsNull(HitOwnership.FromRecord(record).Owner);
    record.AttackerOwnerResolved = true;
    Assert.AreEqual(HitOwnershipState.Owned, HitOwnership.FromRecord(record).State);
    record.AttackerOwner = null;
    Assert.AreEqual(HitOwnershipState.KnownUnowned, HitOwnership.FromRecord(record).State);
  }

  [TestMethod]
  public void NamedEvidenceBeatsALookupAndANamelessAnswerRemainsEmpty()
  {
    Assert.AreEqual("Alice", DamageOwnerEvidence.Resolve("Fluffy", "Alice", _ => "Bob"));
    Assert.AreEqual("Bob", DamageOwnerEvidence.Resolve("Fluffy", null, _ => "Bob"));
    Assert.AreEqual("Bob", DamageOwnerEvidence.Resolve("Fluffy", Labels.Unassigned, _ => "Bob"));
    Assert.IsNull(DamageOwnerEvidence.Resolve("Fluffy", null, _ => null));

    var asked = false;
    Func<string, string?> lookup = _ =>
    {
      asked = true;
      return null;
    };
    Assert.AreEqual("Alice", DamageOwnerEvidence.Resolve("Fluffy", "Alice", lookup));
    Assert.IsFalse(asked, "usable timed evidence must not spend a lookup");
  }

  [TestMethod]
  public void LaterEvidenceWinsAndASameSecondTieIsIndependentOfMergeOrder()
  {
    var forwards = DamageOwnerEvidence.Add(DamageOwnerEvidence.Add(default, "Zoe", 5), "Aaron", 5);
    var backwards = DamageOwnerEvidence.Add(DamageOwnerEvidence.Add(default, "Aaron", 5), "Zoe", 5);
    Assert.AreEqual("Aaron", forwards.Owner);
    Assert.AreEqual("Aaron", backwards.Owner);

    Assert.AreEqual("Zoe", DamageOwnerEvidence.Add(("Aaron", 5), "Zoe", 6).Owner);
    Assert.AreEqual("Aaron", DamageOwnerEvidence.Add(("Aaron", 10), "Zoe", 5).Owner);
    Assert.AreEqual("Aaron", DamageOwnerEvidence.Merge(("Zoe", 5), ("Aaron", 5)).Owner);
    Assert.AreEqual("Aaron", DamageOwnerEvidence.Merge(("Aaron", 5), ("Zoe", 5)).Owner);
  }

  [TestMethod]
  public void MeterKeysGroupAliasesAndKeepRawAnswersApart()
  {
    Assert.AreEqual(new MeterCreditKey("Fluffy", HitOwnershipState.Owned, "Alice"),
      new MeterCreditKey("fluffy", HitOwnershipState.Owned, "ALICE"));
    Assert.AreNotEqual(new MeterCreditKey("Fluffy", HitOwnershipState.KnownUnowned, null),
      new MeterCreditKey("Fluffy", HitOwnershipState.Unresolved, null));

    var keys = new HashSet<MeterCreditKey>
    {
      new("Fluffy", HitOwnershipState.Owned, "Alice"),
      new("fluffy", HitOwnershipState.Owned, "ALICE")
    };
    Assert.AreEqual(1, keys.Count);
  }

  [TestMethod]
  public void TimedEvidenceBeatsAScopedLookupForUnresolvedHits()
  {
    var credit = new DamageOwnerCredit();
    credit.Observe(Owned("Fluffy", "Alice"), 0);
    var unresolved = Unresolved("Fluffy");
    credit.Observe(unresolved, 10);
    credit.Finish(_ => "Bob");
    Assert.AreEqual("Alice", credit.Resolve(unresolved).Owner);
  }

  [TestMethod]
  public void ALaterTimedHitWinsAcrossBuilds()
  {
    var later = new DamageOwnerCredit();
    later.Observe(Owned("Fluffy", "Alice"), 0);
    later.Observe(Owned("Fluffy", "Bob"), 10);
    var unresolved = Unresolved("Fluffy");
    later.Observe(unresolved, 20);
    later.Finish(_ => null);
    Assert.AreEqual("Bob", later.Resolve(unresolved).Owner);
  }

  [TestMethod]
  [DataRow(false)]
  [DataRow(true)]
  public void ASameSecondTieUsesTheSameWinnerWhateverTheObservationOrder(bool reversed)
  {
    var credit = new DamageOwnerCredit();
    if (reversed)
    {
      credit.Observe(Owned("Fluffy", "Aaron"), 5);
      credit.Observe(Owned("Fluffy", "Zoe"), 5);
    }
    else
    {
      credit.Observe(Owned("Fluffy", "Zoe"), 5);
      credit.Observe(Owned("Fluffy", "Aaron"), 5);
    }

    var unresolved = Unresolved("Fluffy");
    credit.Observe(unresolved, 6);
    credit.Finish(_ => null);
    Assert.AreEqual("Aaron", credit.Resolve(unresolved).Owner);
  }

  [TestMethod]
  public void AnUnresolvedHitWithoutEvidenceRemainsUnresolved()
  {
    var credit = new DamageOwnerCredit();
    var unresolved = Unresolved("Fluffy");
    credit.Observe(unresolved, 0);
    credit.Finish(_ => null);
    Assert.AreEqual(HitOwnershipState.Unresolved, credit.Resolve(unresolved).State);
    Assert.IsNull(credit.Resolve(unresolved).Owner);
  }

  [TestMethod]
  public void AnUnresolvedRecordSOnlyUnconfirmedOwnerIsNotATimedAnswer()
  {
    var credit = new DamageOwnerCredit();
    var record = new DamageRecord
    {
      Attacker = "Fluffy", AttackerOwner = "Alice", AttackerOwnerResolved = false
    };

    credit.Observe(record, 0);
    credit.Finish(_ => null);
    Assert.AreEqual(HitOwnershipState.Unresolved, credit.Resolve(record).State);
    Assert.IsNull(credit.Resolve(record).Owner);
  }

  private static DamageRecord Owned(string attacker, string owner) => new()
  {
    Attacker = attacker, AttackerOwner = owner, AttackerOwnerResolved = true
  };

  private static DamageRecord Unresolved(string attacker) => new()
  {
    Attacker = attacker, AttackerOwner = null, AttackerOwnerResolved = false
  };
}
