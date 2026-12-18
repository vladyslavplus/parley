namespace Parley.Crm.Contracts.Audience;

/// <summary>The number of eligible contacts matching a filter and a sample of their identifiers.</summary>
/// <param name="Count">Total number of matching eligible contacts.</param>
/// <param name="Sample">Up to the requested number of matching contact identifiers, in ascending identifier order.</param>
public sealed record CrmAudienceCountSample(int Count, IReadOnlyList<Guid> Sample);
