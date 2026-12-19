namespace EQLogParser;

/// <summary>Frozen identity and class history, queried at each exported record's log time.</summary>
internal static class CaptureExportLens
{
  internal static CaptureExport.Lens Create(EntityTimeline source, IReadOnlyList<string> names)
  {
    var timeline = source.Copy();
    var allNames = names.Concat(timeline.NamesWithIdentity()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    foreach (var name in allNames)
    {
      var owner = PlayerRegistry.Instance.GetPlayerFromPet(name);
      if (!string.IsNullOrEmpty(owner) && !ParserUtil.IsUnattributedName(owner) && !Labels.IsUnassignedOwner(owner))
        owners[name] = owner;
    }

    var classes = PlayerRegistry.Instance.CaptureClassLookup(allNames.Concat(owners.Values)
      .Concat(allNames.Select(ClassificationRules.OwnerInName).OfType<string>()).Distinct(StringComparer.OrdinalIgnoreCase));
    return new CaptureExport.Lens((name, time) => Read(name, time, damage: false), EQDataStore.Instance.SplitSpellName)
    {
      DamageAt = (name, time, ownerInLine) => Read(name, time, damage: true, ownerInLine)
    };

    CaptureExport.Identity Read(string name, long time, bool damage, bool ownerInLine = false)
    {
      var kind = timeline.IdentityAt(name, time);
      var side = FightProjection.SideAt(timeline, name, time) == FightProjection.Side.Player;
      var timed = HitOwnership.FromTimed(timeline.OwnerOf(name, time, out var hasAffiliations), hasAffiliations);
      var owner = damage ? HitOwnership.LineOwner(name, ownerInLine) ?? timed.Owner : timed.Owner;
      if (side && owner is null && kind is not (IdentityKind.Player or IdentityKind.Merc))
      {
        // Only non-damage records infer a possessive from the name alone. Damage knows what the hit actually said.
        if (!damage) owner = ClassificationRules.OwnerInName(name);
        owner ??= timed.WithFallback(owners.GetValueOrDefault(name)).Owner;
      }
      return new CaptureExport.Identity(side, owner ?? string.Empty, classes(name, time), IdentityVocabulary.TypeWord(kind));
    }
  }
}
