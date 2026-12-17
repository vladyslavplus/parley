using System.Text.Json.Serialization;

namespace Parley.Insights.Features.Scoring.Client;

/// <summary>Diagnostics of a per-organization CLV fit, as the scoring service reports them.</summary>
public sealed record ClvFitDiagnosticsResponse(
    [property: JsonPropertyName("customers")] int Customers,
    [property: JsonPropertyName("repeat_customers")] int RepeatCustomers,
    [property: JsonPropertyName("gg_customers")] int GgCustomers,
    [property: JsonPropertyName("frequency_monetary_pearson")] decimal? FrequencyMonetaryPearson,
    [property: JsonPropertyName("frequency_monetary_spearman")] decimal? FrequencyMonetarySpearman,
    [property: JsonPropertyName("population_mean_spend")] decimal PopulationMeanSpend,
    [property: JsonPropertyName("purchase_rate_per_day")] decimal PurchaseRatePerDay,
    [property: JsonPropertyName("population_prior_clv")] decimal PopulationPriorClv,
    [property: JsonPropertyName("bootstrap_replicates_succeeded")] int BootstrapReplicatesSucceeded);
