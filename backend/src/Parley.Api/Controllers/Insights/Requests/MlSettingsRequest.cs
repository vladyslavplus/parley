using System.Text.Json;

namespace Parley.Api.Controllers.Insights.Requests;

/// <summary>Body of an ML settings change.</summary>
/// <param name="MlEnabled">The new state of the switch; required.</param>
/// <param name="Version">Row version the client read; 0 or omitted when the organization had no row.</param>
/// <param name="ActiveUpliftVersion">
/// The uplift model to use. Omitted keeps the stored choice, null resets to the newest synced uplift model, and a string
/// selects that version (it must be an uplift model in the registry).
/// </param>
/// <param name="ActiveClvVersion">
/// The CLV model to use. Omitted keeps the stored choice, null resets to the newest synced CLV model, and a string selects
/// that version (it must be an available CLV model in the registry).
/// </param>
/// <param name="ContactCost">Cost of contacting one customer; omitted or null keeps the stored value.</param>
/// <param name="DefaultConversionValue">
/// Fallback conversion value. Omitted keeps the stored value, null clears it, and a positive number sets it.
/// </param>
public sealed record MlSettingsRequest(
    bool? MlEnabled,
    uint? Version,
    JsonElement ActiveUpliftVersion,
    JsonElement ActiveClvVersion,
    decimal? ContactCost,
    JsonElement DefaultConversionValue);
