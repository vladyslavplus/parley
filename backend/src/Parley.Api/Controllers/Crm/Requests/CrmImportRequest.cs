namespace Parley.Api.Controllers.Crm.Requests;

/// <summary>CSV import preview or start request sent as JSON over the BFF.</summary>
public sealed record CrmImportRequest(
    string? CsvText,
    string? Delimiter,
    IReadOnlyDictionary<string, string>? ColumnMapping,
    string? DuplicateMode);
