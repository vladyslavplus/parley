namespace Parley.Crm.Features.Imports.Shared;

/// <summary>Status and counters of one import as the requester sees it.</summary>
public sealed record CrmImportView(
    Guid Id,
    string Kind,
    string Status,
    string DuplicateMode,
    int TotalRows,
    int ProcessedRows,
    int CreatedRows,
    int UpdatedRows,
    int SkippedRows,
    int FailedRows,
    bool HasErrorReport,
    string? ErrorCode,
    DateTime CreatedAt,
    DateTime? CompletedAt,
    DateTime ExpiresAt);
