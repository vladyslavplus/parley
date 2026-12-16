namespace Parley.Insights.Features.MlSettings.Shared;

/// <summary>The ML switch of the organization, the stored model choices, the effective models, the economics and the row version.</summary>
/// <param name="MlEnabled">True when ML scoring is switched on.</param>
/// <param name="ActiveUpliftVersion">Uplift model the organization chose; null means the newest synced uplift model.</param>
/// <param name="ActiveClvVersion">CLV model the organization chose; null means the newest synced CLV model.</param>
/// <param name="Version">Row version; 0 while the organization has no settings row yet.</param>
/// <param name="EffectiveUpliftVersion">Uplift version the runs and the priority list use now; null when the registry holds none.</param>
/// <param name="EffectiveClvVersion">CLV version the runs use now; null when the registry holds none.</param>
/// <param name="ContactCost">Cost of contacting one customer, subtracted from the expected value.</param>
/// <param name="DefaultConversionValue">Fallback value of a conversion when a contact has no positive CLV; null when unset.</param>
/// <param name="Currency">ISO 4217 currency of the organization, for labeling the economic values.</param>
public sealed record MlSettingsView(
    bool MlEnabled,
    string? ActiveUpliftVersion,
    string? ActiveClvVersion,
    uint Version,
    string? EffectiveUpliftVersion,
    string? EffectiveClvVersion,
    decimal ContactCost,
    decimal? DefaultConversionValue,
    string Currency);
