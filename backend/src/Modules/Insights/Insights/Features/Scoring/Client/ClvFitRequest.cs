using System.Text.Json.Serialization;

namespace Parley.Insights.Features.Scoring.Client;

/// <summary>Body of <c>POST /fit/clv</c>: the organization's anonymized RFM summaries and the fit settings.</summary>
public sealed record ClvFitRequest(
    [property: JsonPropertyName("organization_id")] Guid OrganizationId,
    [property: JsonPropertyName("horizon_days")] int HorizonDays,
    [property: JsonPropertyName("bootstrap_replicates")] int? BootstrapReplicates,
    [property: JsonPropertyName("items")] IReadOnlyList<ClvFitItemRequest> Items);
