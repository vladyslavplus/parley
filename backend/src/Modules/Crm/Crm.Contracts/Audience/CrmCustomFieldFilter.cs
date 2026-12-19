namespace Parley.Crm.Contracts.Audience;

/// <summary>A condition on one contact custom field value.</summary>
/// <param name="Key">Custom field definition key.</param>
/// <param name="Operator">One of <see cref="CrmCustomFieldOperators"/>.</param>
/// <param name="Value">Value the operator compares against; null for operators that need none.</param>
public sealed record CrmCustomFieldFilter(string Key, string Operator, string? Value = null);
