namespace Parley.Insights.Domain.Priority;

/// <summary>
/// The expected value of contacting one customer. The contact value falls back from a positive CLV to the organization
/// default conversion value to the historical average order value, and the contact cost is subtracted from the
/// uplift-weighted value.
/// </summary>
public static class ExpectedContactValue
{
    /// <summary>The value of one converted contact: CLV, then default conversion value, then average order value, then zero.</summary>
    public static decimal ResolveContactValue(decimal? clvValue, decimal? defaultConversionValue, decimal? averageOrderValue)
    {
        if (clvValue is > 0m)
        {
            return clvValue.Value;
        }

        if (defaultConversionValue is > 0m)
        {
            return defaultConversionValue.Value;
        }

        return averageOrderValue is > 0m ? averageOrderValue.Value : 0m;
    }

    /// <summary>Expected value rounded to two decimal places, with halves away from zero.</summary>
    public static decimal Compute(
        decimal uplift,
        decimal? clvValue,
        decimal? defaultConversionValue,
        decimal? averageOrderValue,
        decimal contactCost)
    {
        var contactValue = ResolveContactValue(clvValue, defaultConversionValue, averageOrderValue);
        return Math.Round(uplift * contactValue - contactCost, 2, MidpointRounding.AwayFromZero);
    }
}
