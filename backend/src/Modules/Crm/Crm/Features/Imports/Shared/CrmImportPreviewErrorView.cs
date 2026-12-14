namespace Parley.Crm.Features.Imports.Shared;

/// <summary>One localized row error of a preview.</summary>
public sealed record CrmImportPreviewErrorView(
    int RowNumber,
    string Field,
    string ErrorCode,
    string Message,
    string RawIdentifier);
