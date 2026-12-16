using Parley.SharedKernel.Persistence.Entities;

namespace Parley.Insights.Domain.Ml;

/// <summary>The ML switch of an organization. One row per organization; the version is the row's xmin.</summary>
public sealed class MlSetting : BusinessEntity
{
    public bool MlEnabled { get; set; }

    public string? ActiveUpliftVersion { get; set; }

    public string? ActiveClvVersion { get; set; }

    /// <summary>Cost of contacting one customer, subtracted from the expected value of the contact.</summary>
    public decimal ContactCost { get; set; }

    /// <summary>Organization-wide fallback value of a conversion when a contact has no positive CLV.</summary>
    public decimal? DefaultConversionValue { get; set; }

    public Guid? UpdatedBy { get; set; }
}
