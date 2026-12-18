namespace Parley.Campaigns.Domain.Segments;

/// <summary>A condition on one contact custom field value.</summary>
/// <param name="Key">Custom field definition key.</param>
/// <param name="Operator">One of <see cref="SegmentCustomFieldOperators"/>.</param>
/// <param name="Value">Value the operator compares against; null for operators that need none.</param>
public sealed record SegmentCustomFieldFilter(string Key, string Operator, string? Value = null);
