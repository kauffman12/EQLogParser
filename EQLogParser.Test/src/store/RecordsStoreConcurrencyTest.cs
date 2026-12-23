using System.Collections.Concurrent;

namespace EQLogParser;

/*
 * Parsing lanes share the cast cache. A prune clears vacated slots, so the eight-second query must walk them
 * under the writers' lock order (cache → history). Readers and writers must all finish without tearing or deadlock.
 */
[TestClass]
[DoNotParallelize]
public class RecordsStoreConcurrencyTest
{
  private const int PerLane = 30_000;

  [TestInitialize]
  public void ClearStores() => RecordsStore.Instance.Clear();

  [TestCleanup]
  public void CleanupStores() => RecordsStore.Instance.Clear();

  [TestMethod]
  public void CastStormWithConcurrentPruneNeverTears()
  {
    // Add's ambiguity branch is the ONLY thing that fills _playerAmbiguityCastCache, and it needs a SpellData flagged
    // ambiguous; the caches key off spell.Spell.
    var ambiguous = new SpellData { Name = "Chill Skin", HasAmbiguity = true };

    var errors = new ConcurrentQueue<Exception>();

    /*
     * Both lanes advance LOG time in 40 s steps (a quarter of the 120 s cast-history horizon), so `PruneCastHistoryLocked`
     * re-arms and sweeps almost every cast — which is precisely the half that clears list slots. The phase offset just
     * keeps the two writers from stepping in lockstep.
     */
    var writers = new[]
    {
      Task.Run(() => StampCasts(ambiguous, "Storm A", 0, errors)),
      Task.Run(() => StampCasts(ambiguous, "Storm B", PerLane / 2 * 40, errors)),
    };

    var readers = new[]
    {
      Task.Run(() => QuerySpells(errors)),
      Task.Run(() => QuerySpells(errors)),
    };

    Assert.IsTrue(Task.WaitAll([.. writers, .. readers], TimeSpan.FromSeconds(120)), "cast-cache storm did not finish");

    Assert.IsTrue(errors.IsEmpty,
      $"cast-cache storm tore the shared state {errors.Count} time(s): {errors.FirstOrDefault()?.GetType().Name}: {errors.FirstOrDefault()?.Message}");
  }

  private static void StampCasts(SpellData spellData, string caster, long startS, ConcurrentQueue<Exception> errors)
  {
    try
    {
      for (var i = 0; i < PerLane; i++)
      {
        var t = startS + (long)i * 40;
        RecordsStore.Instance.Add(new SpellCast { Caster = caster, Spell = $"Storm Spell {i % 7}", SpellData = spellData }, t);
      }
    }
    catch (Exception e)
    {
      errors.Enqueue(e);
    }
  }

  private static void QuerySpells(ConcurrentQueue<Exception> errors)
  {
    try
    {
      for (var i = 0; i < PerLane; i++)
      {
        RecordsStore.Instance.HasQualifyingCast($"Storm Spell {i % 7}", null, false, 8, (long)i * 40);
      }
    }
    catch (Exception e)
    {
      errors.Enqueue(e);
    }
  }
}
