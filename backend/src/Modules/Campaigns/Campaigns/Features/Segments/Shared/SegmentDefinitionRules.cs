using Parley.Campaigns.Domain.Segments;

namespace Parley.Campaigns.Features.Segments.Shared;

/// <summary>Brings a definition to its stored form: trimmed, normalized codes, no duplicates, canonical child groups.</summary>
public static class SegmentDefinitionRules
{
    public static SegmentDefinition Normalize(SegmentDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        return new SegmentDefinition
        {
            Match = NormalizeMatch(definition.Match),
            OwnerUserIds = definition.OwnerUserIds.Distinct().Order().ToList(),
            CountryCodes = definition.CountryCodes
                .Select(code => code?.Trim().ToUpperInvariant() ?? string.Empty)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToList(),
            TagIds = definition.TagIds.Distinct().Order().ToList(),
            RfmSegments = NormalizeNames(definition.RfmSegments),
            ClvSegments = NormalizeNames(definition.ClvSegments),
            UpliftSegments = NormalizeNames(definition.UpliftSegments),
            DaysSinceLastOrder = definition.DaysSinceLastOrder,
            DealStageIds = definition.DealStageIds.Distinct().Order().ToList(),
            CustomFields = definition.CustomFields
                .Select(filter => filter is null
                    ? new SegmentCustomFieldFilter(string.Empty, string.Empty, null)
                    : NormalizeCustomField(filter))
                .ToList(),
            Groups = definition.Groups
                .Select(group => group is null ? new SegmentDefinition() : Normalize(group))
                .ToList(),
        };
    }

    private static string NormalizeMatch(string? match) =>
        string.IsNullOrWhiteSpace(match) ? SegmentMatchModes.All : match.Trim().ToLowerInvariant();

    private static List<string> NormalizeNames(IEnumerable<string?> names) =>
        names
            .Select(name => name?.Trim() ?? string.Empty)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

    private static SegmentCustomFieldFilter NormalizeCustomField(SegmentCustomFieldFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var key = filter.Key?.Trim().ToLowerInvariant() ?? string.Empty;
        var operation = filter.Operator?.Trim().ToLowerInvariant() ?? string.Empty;
        var value = SegmentCustomFieldOperators.RequiresValue(operation) ? filter.Value?.Trim() : null;
        return new SegmentCustomFieldFilter(key, operation, value);
    }
}
