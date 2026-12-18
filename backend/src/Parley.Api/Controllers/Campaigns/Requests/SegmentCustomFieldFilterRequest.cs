using Parley.Campaigns.Domain.Segments;

namespace Parley.Api.Controllers.Campaigns.Requests;

/// <summary>Custom field condition of a segment definition as sent by the client.</summary>
/// <param name="Key">Custom field definition key.</param>
/// <param name="Operator">Filter operator.</param>
/// <param name="Value">Value compared against; null for operators that need none.</param>
public sealed record SegmentCustomFieldFilterRequest(string? Key, string? Operator, string? Value)
{
    public SegmentCustomFieldFilter ToFilter() =>
        new(Key ?? string.Empty, Operator ?? string.Empty, Value);
}
