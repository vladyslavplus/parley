namespace Parley.Crm.Features.Imports.Shared;

/// <summary>Validation result of a CSV import preview: counts, sampled rows and sampled row errors.</summary>
public sealed record CrmImportPreviewView(
    string Kind,
    int TotalRows,
    int ValidRows,
    int CreateRows,
    int UpdateRows,
    int DuplicateRows,
    int InvalidRows,
    bool HasMoreErrors,
    IReadOnlyList<CrmImportPreviewSampleRowView> SampleRows,
    IReadOnlyList<CrmImportPreviewErrorView> Errors);
