namespace Parley.Insights.Features.MlSettings.Update;

/// <summary>
/// A requested CLV model choice. A null <see cref="Version"/> resets the organization to the newest synced CLV model.
/// </summary>
/// <param name="Version">Version of the CLV model to use; null or empty means the newest synced one.</param>
public sealed record ActiveClvChange(string? Version);
