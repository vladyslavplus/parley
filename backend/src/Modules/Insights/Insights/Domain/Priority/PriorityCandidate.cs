namespace Parley.Insights.Domain.Priority;

/// <summary>One contact that passed the priority rules, before it is ranked among its owner's contacts.</summary>
/// <param name="ContactId">The contact.</param>
/// <param name="OwnerUserId">Owner of the contact; null when unowned.</param>
/// <param name="Segment">RFM segment of the contact on the build day.</param>
/// <param name="Value">Priority value; higher ranks first.</param>
/// <param name="ReasonCodes">Reason codes that explain the value.</param>
/// <param name="SuggestedAction">Next action code.</param>
/// <param name="Mode">The mode the value was computed in: ml when the uplift scores were used, rfm otherwise.</param>
/// <param name="UpliftValue">Uplift the model estimated for the contact; null outside the ML mode and for an unscored contact.</param>
/// <param name="UpliftSegment">Uplift segment the model gave the contact; null outside the ML mode and for an unscored contact.</param>
/// <param name="ExpectedValue">Expected value of the contact in the ML mode; null outside the ML mode and for an unscored contact.</param>
/// <param name="ClvValue">CLV of the contact in the ML mode; null when there is no CLV score.</param>
/// <param name="ClvSegment">CLV segment of the contact in the ML mode; null when there is no CLV segment.</param>
public sealed record PriorityCandidate(
    Guid ContactId,
    Guid? OwnerUserId,
    string Segment,
    decimal Value,
    IReadOnlyList<string> ReasonCodes,
    string SuggestedAction,
    string Mode = PriorityModes.Rfm,
    decimal? UpliftValue = null,
    string? UpliftSegment = null,
    decimal? ExpectedValue = null,
    decimal? ClvValue = null,
    string? ClvSegment = null);
