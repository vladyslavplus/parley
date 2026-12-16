namespace Parley.Insights.Contracts.Clv;

/// <summary>The CLV summary of one contact: its segment, value, probability alive and the model version that scored it.</summary>
/// <param name="Segment">One of the values of <see cref="ClvSegmentNames"/>.</param>
/// <param name="Value">Expected customer lifetime value over the model horizon.</param>
/// <param name="PAlive">Probability that the contact is still alive, when the score holds it.</param>
/// <param name="ModelVersion">Version of the CLV model that produced the score; null for a row without one.</param>
public sealed record ContactClvSummary(string Segment, decimal Value, decimal? PAlive, string? ModelVersion);
