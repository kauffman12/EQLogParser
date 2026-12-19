using System.Collections;

namespace EQLogParser
{
  internal class DamageGroupCollection : RecordGroupCollection
  {
    private readonly DamageValidator _damageValidator;
    private readonly Func<DamageRecord, DamageHitCredit> _creditOf;

    internal DamageGroupCollection(List<List<ActionGroup>> recordGroups, DamageValidator validator = null,
      Func<DamageRecord, DamageHitCredit> creditOf = null) : base(recordGroups)
    {
      _damageValidator = validator ?? new DamageValidator(AppSettings.IsAssassinateDamageEnabled, AppSettings.IsBaneDamageEnabled,
        AppSettings.IsDamageShieldDamageEnabled, AppSettings.IsFinishingBlowDamageEnabled, AppSettings.IsHeadshotDamageEnabled,
        AppSettings.IsSlayUndeadDamageEnabled);
      _creditOf = creditOf;
    }

    protected override bool IsValid(RecordWrapper wrapper)
    {
      return wrapper.Record is DamageRecord record && _damageValidator.IsValid(record);
    }

    protected override bool TryFill(RecordWrapper wrapper, DataPoint into)
    {
      if (wrapper.Record is not DamageRecord record) return false;

      var attacker = record.Attacker;
      var credit = _creditOf?.Invoke(record) ?? DefaultCredit(attacker, record);
      into.PlayerName = credit.IsPetContribution ? credit.Row.Person : null;
      into.RowCredit = credit.Row;
      into.Type = record.Type;
      into.Total = record.Total;
      into.ModifiersMask = record.ModifiersMask;
      into.Name = attacker;
      into.CurrentTime = wrapper.BeginTime;
      return true;
    }

    private static DamageHitCredit DefaultCredit(string attacker, DamageRecord record)
    {
      var ownership = HitOwnership.FromRecord(record);
      return new DamageHitCredit(DamageCreditId.ForHit(attacker, ownership.Owner, false), ownership.IsOwned);
    }
  }

  internal class HealGroupCollection : RecordGroupCollection
  {
    internal HealGroupCollection(List<List<ActionGroup>> recordGroups) : base(recordGroups)
    {
    }

    protected override bool IsValid(RecordWrapper wrapper)
    {
      return true; // validated when healing groups are initially built in the manager
    }

    protected override bool TryFill(RecordWrapper wrapper, DataPoint into)
    {
      if (wrapper.Record is not HealRecord record) return false;

      into.Name = record.Healer;
      into.RowCredit = DamageCreditId.Actor(record.Healer);
      into.Type = record.Type;
      into.Total = record.Total;
      into.ModifiersMask = record.ModifiersMask;
      into.CurrentTime = wrapper.BeginTime;
      return true;
    }
  }

  internal class TankGroupCollection : RecordGroupCollection
  {
    private readonly int _damageType;

    internal TankGroupCollection(List<List<ActionGroup>> recordGroups, int damageType) : base(recordGroups)
    {
      _damageType = damageType;
    }

    protected override bool IsValid(RecordWrapper wrapper)
    {
      return wrapper.Record is DamageRecord damage
             && (_damageType == 0 || (_damageType == 1 && StatsUtil.IsMelee(damage)) || (_damageType == 2 && !StatsUtil.IsMelee(damage)));
    }

    protected override bool TryFill(RecordWrapper wrapper, DataPoint into)
    {
      if (wrapper.Record is not DamageRecord record) return false;

      into.Name = record.Defender;
      into.RowCredit = DamageCreditId.Actor(record.Defender);
      into.Type = record.Type;
      into.Total = record.Total;
      into.ModifiersMask = record.ModifiersMask;
      into.CurrentTime = wrapper.BeginTime;
      return true;
    }
  }

  // A walk is single-pass and clears then reuses one DataPoint. Aggregate each value immediately; never retain it.
  internal abstract class RecordGroupCollection : IEnumerable<DataPoint>
  {
    private readonly RecordWrapper _wrapper = new();
    private readonly DataPoint _point = new();

    private readonly List<List<ActionGroup>> _recordGroups;
    private int _currentGroup;
    private int _currentBlock;
    private int _currentRecord;

    internal RecordGroupCollection(List<List<ActionGroup>> recordGroups)
    {
      _recordGroups = recordGroups;
      _currentGroup = 0;
      _currentBlock = 0;
      _currentRecord = 0;
    }

    public IEnumerator<DataPoint> GetEnumerator()
    {
      for (; _currentGroup < _recordGroups.Count; _currentGroup++)
      {
        var blocks = _recordGroups[_currentGroup];

        for (; _currentBlock < blocks.Count; _currentBlock++)
        {
          var block = blocks[_currentBlock];
          var actions = block.Actions;

          for (; _currentRecord < actions.Count; _currentRecord++)
          {
            /* One wrapper, re-pointed: it exists to carry the block's time beside the record, nothing more. */
            _wrapper.Record = actions[_currentRecord];
            _wrapper.BeginTime = block.BeginTime;

            if (!IsValid(_wrapper)) continue;

            /* Reset here rather than in each subclass: a subclass that forgets one field would leak the previous record into it. */
            ClearTo(_point);

            /* `false` means this record is not the kind this collection reads — skipping it is the old `Create` returning null. */
            if (TryFill(_wrapper, _point)) yield return _point;
          }

          _currentRecord = 0;
        }

        _currentBlock = 0;
      }
    }

    protected virtual bool IsValid(RecordWrapper wrapper)
    {
      return false;
    }

    /*
     * Write EVERY field this collection answers with — and only after `ClearTo` has reset the DTO. Returning false is how a
     * subclass declines a record; the walk then yields nothing rather than handing out half-written state.
     */
    protected abstract bool TryFill(RecordWrapper wrapper, DataPoint into);

    IEnumerator IEnumerable.GetEnumerator()
    {
      return GetEnumerator();
    }

    /*
     * The reset is not decoration: the instance outlives every record, so a field nobody writes would keep the value the
     * PREVIOUS record left in it. `RecordGroupCollectionTest` proves every untouched field stays default across a walk.
     */
    protected static void ClearTo(DataPoint into)
    {
      into.Name = null;
      into.PlayerName = null;
      into.RowCredit = default;
      into.Type = null;
      into.Total = 0;
      into.ModifiersMask = 0;
      into.CurrentTime = 0;
      into.Avg = 0;
      into.FightTotal = 0;
      into.FightHits = 0;
      into.FightCritHits = 0;
      into.FightTcHits = 0;
      into.RollingTotal = 0;
      into.RollingDps = 0;
      into.CritsPerSecond = 0;
      into.TcPerSecond = 0;
      into.AttemptsPerSecond = 0;
      into.HitsPerSecond = 0;
      into.TotalPerSecond = 0;
      into.ValuePerSecond = 0;
      into.CritRate = 0;
      into.TcRate = 0;
      into.BeginTime = 0;
      into.DateTime = default;
    }

    internal sealed class RecordWrapper : TimedAction
    {
      internal IAction Record { get; set; }
    }
  }
}
