namespace Parley.Campaigns.Domain.Segments;

/// <summary>
/// Typed filter tree of a segment. An empty list (or a null day count) leaves that filter open; within a group every
/// filter that is set must pass when <see cref="Match"/> is <see cref="SegmentMatchModes.All"/>, or at least one when it
/// is <see cref="SegmentMatchModes.Any"/>. Groups nest with their own match mode.
/// </summary>
public sealed class SegmentDefinition
{
    /// <summary><see cref="SegmentMatchModes.All"/> or <see cref="SegmentMatchModes.Any"/> for the criteria of this group.</summary>
    public string Match { get; set; } = SegmentMatchModes.All;

    /// <summary>Owners whose contacts match. Empty means any owner, including none.</summary>
    public List<Guid> OwnerUserIds { get; set; } = [];

    /// <summary>ISO 3166-1 alpha-2 codes whose contacts match. Empty means any country.</summary>
    public List<string> CountryCodes { get; set; } = [];

    /// <summary>Tags a contact must carry; a contact must have every listed tag.</summary>
    public List<Guid> TagIds { get; set; } = [];

    /// <summary>RFM segment names validated against the known RFM segments.</summary>
    public List<string> RfmSegments { get; set; } = [];

    /// <summary>CLV segment names. Defaults to an empty list so stored definitions without the field read as open.</summary>
    public List<string> ClvSegments { get; set; } = [];

    /// <summary>Uplift segment names validated against the known uplift segments.</summary>
    public List<string> UpliftSegments { get; set; } = [];

    /// <summary>Contacts whose last order is at most this many days before the evaluation instant.</summary>
    public int? DaysSinceLastOrder { get; set; }

    /// <summary>Deal stages; a contact matches when it has at least one live deal in any listed stage.</summary>
    public List<Guid> DealStageIds { get; set; } = [];

    /// <summary>Conditions on contact custom field values.</summary>
    public List<SegmentCustomFieldFilter> CustomFields { get; set; } = [];

    /// <summary>Nested rule groups evaluated with the group's match mode.</summary>
    public List<SegmentDefinition> Groups { get; set; } = [];
}
