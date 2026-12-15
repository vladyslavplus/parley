namespace Parley.Crm.Features.Imports.Shared;

/// <summary>One sampled preview row: the planned action, identifier, localized summary and mapped values.</summary>
public sealed record CrmImportPreviewSampleRowView(
    int RowNumber,
    string Action,
    string Identifier,
    string Summary,
    IReadOnlyDictionary<string, string> Values);
