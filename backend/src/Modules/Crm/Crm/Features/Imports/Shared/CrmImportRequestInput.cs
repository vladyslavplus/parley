namespace Parley.Crm.Features.Imports.Shared;

/// <summary>Raw CSV import request fields shared by preview and start commands.</summary>
public sealed record CrmImportRequestInput(
    string? CsvText,
    string? Delimiter,
    IReadOnlyDictionary<string, string>? ColumnMapping,
    string? DuplicateMode);
