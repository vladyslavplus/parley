using Parley.Crm.Domain.Imports;

namespace Parley.Crm.Features.Imports.Shared;

public static class CrmImportViews
{
    public static CrmImportView ToView(CrmImport import, DateTime nowUtc) => new(
        import.Id,
        import.Kind,
        import.Status,
        import.DuplicateMode,
        import.TotalRows,
        import.ProcessedRows,
        import.CreatedRows,
        import.UpdatedRows,
        import.SkippedRows,
        import.FailedRows,
        HasErrorReport(import, nowUtc),
        import.ErrorCode,
        import.CreatedAt,
        import.CompletedAt,
        import.ExpiresAt);

    private static bool HasErrorReport(CrmImport import, DateTime nowUtc) =>
        string.Equals(import.Status, CrmImportStatuses.Completed, StringComparison.Ordinal)
        && import.ErrorReportFileName is not null
        && import.FailedRows > 0
        && import.ExpiresAt > nowUtc;
}
