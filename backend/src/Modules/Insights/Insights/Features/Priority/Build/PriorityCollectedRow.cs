using Parley.Insights.Contracts.Scores;
using Parley.Insights.Domain.Priority;

namespace Parley.Insights.Features.Priority.Build;

/// <summary>One contact of the build day with the facts and ML scores read for it.</summary>
internal sealed record PriorityCollectedRow(
    PriorityInputRow Row,
    PriorityFacts Facts,
    ContactScore? Uplift,
    decimal? ClvValue,
    string? ClvSegment);
