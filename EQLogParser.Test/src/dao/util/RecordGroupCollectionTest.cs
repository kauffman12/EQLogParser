using System.Reflection;

using EQLogParser;
using Microsoft.VisualStudio.TestTools.UnitTesting;

#nullable enable annotations

namespace EQLogParser;

/*
 * The record→DataPoint walk, and the two things it now promises.
 *
 * A walk used to allocate a `RecordWrapper` and a `DataPoint` for EVERY record: on a whole-capture selection that is 4.6 M
 * pairs — 960 MB of garbage measured over one damage-board build (docs/DesignNotes.md → the board-cost section) — plus an
 * identity-store lookup per record to answer a question with dozens of distinct answers. Both are gone, and what replaced
 * them is aliasing, so these tests are the seam's contract:
 *
 *  - **one instance for the whole walk**, handed out again per record (`TheWalkHandsOutOneDataPointInstance`), because that
 *    is what a consumer must assume when it decides whether it may keep a value;
 *  - **every field written or reset per record** (`AnUntouchedFieldNeverSurvivesIntoTheNextRecord`), checked by reflection so a
 *    new `DataPoint` property is covered the day somebody adds it — a stale carry-over would otherwise be a value from the
 *    previous record wearing the current one;
 *  - **placement**: the supplied resolver is the only ownership door; a raw record's unconfirmed owner word
 *    and a global name lookup may not reopen it behind a build.
 *
 * Board totals themselves are pinned elsewhere — DamageBoardGoldenTest/TankingBoardGoldenTest cover the same walk through
 * the real builder, and they are what says this is a performance change rather than a numbers change.
 */
[TestClass]
[DoNotParallelize]
public class RecordGroupCollectionTest
{
  private const double T0 = FixtureTime.Base;

  [TestInitialize]
  public void Setup() => PlayerRegistry.Instance.Clear();

  [TestCleanup]
  public void Cleanup()
  {
    PlayerRegistry.Instance.Clear();
    IdentityLookup.LiveOwner = null;
  }

  // ── one instance, every field fresh ───────────────────────────────────

  [TestMethod]
  public void TheWalkHandsOutOneDataPointInstance()
  {
    var groups = Groups(
      Block(T0, Damage("Reisil", "an ice lion", 100)),
      Block(T0 + 2, Damage("Kilsa", "an ice lion", 200)),
      Block(T0 + 4, Damage("Rune", "an ice lion", 300)));

    var seen = new List<DataPoint>();
    foreach (var point in new DamageGroupCollection(groups)) seen.Add(point);

    Assert.AreEqual(3, seen.Count, "every record should reach the walk");
    Assert.AreSame(seen[0], seen[1], "the walk reuses one DataPoint; a consumer must not retain what it is handed");
    Assert.AreSame(seen[1], seen[2]);

    /* And the last write wins on that shared instance, which is the aliasing law stated as an observable. */
    Assert.AreEqual("Rune", seen[0].Name);
  }

  [TestMethod]
  public void AnUntouchedFieldNeverSurvivesIntoTheNextRecord()
  {
    /* Fields a damage walk answers with. Everything else on the DTO has to read default on every record it yields. */
    var written = new HashSet<string>
    {
      nameof(DataPoint.Name), nameof(DataPoint.PlayerName), nameof(DataPoint.RowCredit), nameof(DataPoint.Type),
      nameof(DataPoint.Total), nameof(DataPoint.ModifiersMask), nameof(DataPoint.CurrentTime),
    };

    var properties = typeof(DataPoint).GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.CanRead && !written.Contains(p.Name))
        .ToArray();

    Assert.IsTrue(properties.Length > 10, "the reflection sweep should cover most of the DTO, not nothing");

    var groups = Groups(
        Block(T0, new DamageRecord { Attacker = "Reisil", Defender = "an ice lion", Total = 5, Type = Labels.Melee, SubType = Labels.Melee, ModifiersMask = LineModifiersParser.Crit }),
        Block(T0 + 1, new DamageRecord { Attacker = "Kilsa", Defender = "an ice lion", Total = 6, Type = Labels.Bane, SubType = Labels.Bane }));

    var walked = 0;
    foreach (var point in new DamageGroupCollection(groups))
    {
      walked++;
      foreach (var property in properties)
      {
        var value = property.GetValue(point);
        var isDefault = value is null
                        || value.Equals(0L) || value.Equals(0) || value.Equals(0u)
                        || value.Equals(0.0) || value.Equals(default(DateTime));
        Assert.IsTrue(isDefault, $"{property.Name} carried {value} into record {walked} from an earlier one");
      }
    }

    Assert.AreEqual(2, walked);
  }

  // ── placement: one supplied answer, no hidden questions ───────────────

  [TestMethod]
  public void TheWalkUsesTheSuppliedOwnershipAnswerAndAsksNothingElse()
  {
    var asks = 0;
    IdentityLookup.LiveOwner = _ =>
    {
      asks++;
      return "Kilsa";
    };

    var knownUnowned = Damage("Fido", "an ice lion", 50);
    knownUnowned.AttackerOwnerResolved = true;
    var owned = Damage("Fido", "an ice lion", 100);
    owned.AttackerOwnerResolved = true;
    owned.AttackerOwner = "Reisil";
    var unconfirmed = Damage("Fido", "an ice lion", 75);
    unconfirmed.AttackerOwner = "Reisil";

    var owners = new List<string?>();
    foreach (var point in new DamageGroupCollection(
               Groups(Block(T0, knownUnowned), Block(T0 + 1, owned), Block(T0 + 2, unconfirmed))))
    {
      owners.Add(point.PlayerName);
      if (point.RowCredit.Kind == DamageCreditRowKind.OwnerCombined) Assert.AreEqual(point.PlayerName, point.RowCredit.Person);
      else Assert.IsNull(point.PlayerName);
    }

    CollectionAssert.AreEqual(new[] { (string?)null, "Reisil", null }, owners,
      "a timed answer owns the point; an unconfirmed word and a saved owner may not place it");
    Assert.AreEqual(0, asks, "the ownership door is the resolver already supplied to this walk");
  }

  [TestMethod]
  public void ARecordOfTheWrongKindReachesNoPointAtAll()
  {
    var damageBlock = Block(T0, Damage("Reisil", "an ice lion", 100));
    damageBlock.Actions.Add(new HealRecord { Healer = "Kilsa", Healed = "Reisil", Total = 900, Type = Labels.Heal, SubType = Labels.Heal });
    var mixed = new List<List<ActionGroup>> { new() { damageBlock, new ActionGroup { BeginTime = T0 + 1 } } };

    var names = new List<string>();
    foreach (var point in new DamageGroupCollection(mixed)) names.Add(point.Name);

    CollectionAssert.AreEqual(new[] { "Reisil" }, names, "a heal line must not appear in a damage walk, and must not leak the previous record's fields");

    /* The tanking walk reads the DEFENDER of the same records — pinned so the two seams cannot drift apart. */
    var taken = new List<string>();
    var tankGroups = new List<List<ActionGroup>> { new() { Block(T0, Damage("Reisil", "an ice lion", 100)) } };
    foreach (var point in new TankGroupCollection(tankGroups, 0)) taken.Add(point.Name);
    CollectionAssert.AreEqual(new[] { "an ice lion" }, taken);
  }

  // ── fixtures ──────────────────────────────────────────────────────────

  private static DamageRecord Damage(string attacker, string defender, uint total) => new()
  {
    Attacker = attacker,
    Defender = defender,
    Total = total,
    Type = Labels.Melee,
    SubType = Labels.Melee,
  };

  private static ActionGroup Block(double beginTime, params DamageRecord[] records)
  {
    var block = new ActionGroup { BeginTime = beginTime };
    foreach (var record in records) block.Actions.Add(record);
    return block;
  }

  private static List<List<ActionGroup>> Groups(params ActionGroup[] blocks) => [new List<ActionGroup>(blocks)];
}
