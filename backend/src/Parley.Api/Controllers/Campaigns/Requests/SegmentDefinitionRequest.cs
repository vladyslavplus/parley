using Parley.Campaigns.Domain.Segments;

namespace Parley.Api.Controllers.Campaigns.Requests;

/// <summary>Filter definition of a segment as sent by the client. Missing lists mean open filters.</summary>
/// <param name="OwnerUserIds">Owners whose contacts match.</param>
/// <param name="CountryCodes">ISO alpha-2 country codes whose contacts match.</param>
/// <param name="TagIds">Tags a contact must carry.</param>
/// <param name="RfmSegments">RFM segment names.</param>
/// <param name="DaysSinceLastOrder">Recency filter in days.</param>
/// <param name="ClvSegments">CLV segment names.</param>
/// <param name="Match">How the group combines its criteria and child groups.</param>
/// <param name="UpliftSegments">Uplift segment names.</param>
/// <param name="DealStageIds">Deal stages a contact must have a live deal in.</param>
/// <param name="CustomFields">Contact custom field conditions.</param>
/// <param name="Groups">Nested rule groups.</param>
public sealed record SegmentDefinitionRequest(
    IReadOnlyList<Guid>? OwnerUserIds,
    IReadOnlyList<string>? CountryCodes,
    IReadOnlyList<Guid>? TagIds,
    IReadOnlyList<string>? RfmSegments,
    int? DaysSinceLastOrder,
    IReadOnlyList<string>? ClvSegments = null,
    string? Match = null,
    IReadOnlyList<string>? UpliftSegments = null,
    IReadOnlyList<Guid>? DealStageIds = null,
    IReadOnlyList<SegmentCustomFieldFilterRequest>? CustomFields = null,
    IReadOnlyList<SegmentDefinitionRequest>? Groups = null)
{
    public SegmentDefinition ToDefinition() => new()
    {
        Match = Match ?? SegmentMatchModes.All,
        OwnerUserIds = OwnerUserIds?.ToList() ?? [],
        CountryCodes = CountryCodes?.ToList() ?? [],
        TagIds = TagIds?.ToList() ?? [],
        RfmSegments = RfmSegments?.ToList() ?? [],
        ClvSegments = ClvSegments?.ToList() ?? [],
        UpliftSegments = UpliftSegments?.ToList() ?? [],
        DaysSinceLastOrder = DaysSinceLastOrder,
        DealStageIds = DealStageIds?.ToList() ?? [],
        CustomFields = CustomFields?.Select(filter => filter?.ToFilter() ?? new SegmentCustomFieldFilter(string.Empty, string.Empty, null)).ToList() ?? [],
        Groups = Groups?.Select(group => group?.ToDefinition() ?? new SegmentDefinition()).ToList() ?? [],
    };
}
