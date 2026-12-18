namespace Parley.Campaigns.Domain.Segments;

/// <summary>
/// Pure inspection helpers of a segment rule tree. The audience itself is filtered in PostgreSQL through the CRM
/// audience reader; these helpers tell the callers which scores a tree needs and whether a group carries any criterion.
/// </summary>
public static class SegmentAudienceRules
{
    /// <summary>True when the tree sets at least one active criterion or a non-empty subgroup.</summary>
    public static bool HasAnyCriterion(SegmentDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        return definition.OwnerUserIds.Count > 0
            || definition.CountryCodes.Count > 0
            || definition.TagIds.Count > 0
            || definition.RfmSegments.Count > 0
            || definition.ClvSegments.Count > 0
            || definition.UpliftSegments.Count > 0
            || definition.DaysSinceLastOrder is not null
            || definition.DealStageIds.Count > 0
            || definition.CustomFields.Count > 0
            || definition.Groups.Any(HasAnyCriterion);
    }

    /// <summary>True when the tree sets an RFM filter, which needs insights data.</summary>
    public static bool NeedsRfm(SegmentDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return definition.RfmSegments.Count > 0 || definition.Groups.Any(NeedsRfm);
    }

    /// <summary>True when the tree sets a CLV segment filter, which needs CLV scores.</summary>
    public static bool NeedsClv(SegmentDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return definition.ClvSegments.Count > 0 || definition.Groups.Any(NeedsClv);
    }

    /// <summary>True when the tree sets an uplift segment filter, which needs uplift scores.</summary>
    public static bool NeedsUplift(SegmentDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return definition.UpliftSegments.Count > 0 || definition.Groups.Any(NeedsUplift);
    }

    /// <summary>Every custom field filter of the tree in depth-first order, including filters inside subgroups.</summary>
    public static IReadOnlyList<SegmentCustomFieldFilter> CollectCustomFieldFilters(SegmentDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        var filters = new List<SegmentCustomFieldFilter>();
        Collect(definition, filters);
        return filters;

        static void Collect(SegmentDefinition node, List<SegmentCustomFieldFilter> collected)
        {
            collected.AddRange(node.CustomFields);
            foreach (var group in node.Groups)
            {
                if (group is not null)
                {
                    Collect(group, collected);
                }
            }
        }
    }
}
