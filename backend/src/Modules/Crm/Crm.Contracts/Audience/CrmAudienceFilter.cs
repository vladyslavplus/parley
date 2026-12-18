namespace Parley.Crm.Contracts.Audience;

/// <summary>
/// Recursive filter tree of a campaign audience. Each node combines its own active criteria, the resolved membership sets
/// and its child groups with <see cref="Match"/>. Empty lists and a null recency bound leave a filter open.
/// </summary>
public sealed class CrmAudienceFilter
{
    /// <summary>An open filter that matches every eligible contact.</summary>
    public static CrmAudienceFilter Empty { get; } = new();

    /// <summary><see cref="CrmAudienceMatchModes.All"/> or <see cref="CrmAudienceMatchModes.Any"/>.</summary>
    public string Match { get; init; } = CrmAudienceMatchModes.All;

    public IReadOnlyList<Guid> OwnerUserIds { get; init; } = [];

    public IReadOnlyList<string> CountryCodes { get; init; } = [];

    public IReadOnlyList<Guid> TagIds { get; init; } = [];

    public DateTime? LastOrderAtMinUtc { get; init; }

    public IReadOnlyList<Guid> DealStageIds { get; init; } = [];

    public IReadOnlyList<CrmCustomFieldFilter> CustomFields { get; init; } = [];

    /// <summary>Resolved membership lists; a contact must belong to the set for the set's predicate to hold.</summary>
    public IReadOnlyList<IReadOnlyList<Guid>> IncludedContactIdSets { get; init; } = [];

    public IReadOnlyList<CrmAudienceFilter> Groups { get; init; } = [];
}
