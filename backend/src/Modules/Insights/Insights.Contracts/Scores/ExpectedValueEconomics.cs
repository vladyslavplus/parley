namespace Parley.Insights.Contracts.Scores;

/// <summary>
/// The economics one expected-value calculation uses. A caller reads it once and passes it to every batch, so one
/// audience never mixes two settings.
/// </summary>
/// <param name="ContactCost">Cost of contacting one customer.</param>
/// <param name="DefaultConversionValue">Organization default conversion value; null when not configured.</param>
public sealed record ExpectedValueEconomics(decimal ContactCost, decimal? DefaultConversionValue);
