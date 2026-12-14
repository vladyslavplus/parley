using Parley.Crm.Shared;
using Parley.SharedKernel.Persistence.Entities;

namespace Parley.Crm.Domain.Imports;

/// <summary>
/// A requested CSV import of contacts or orders. The row is created at request time together with
/// the uploaded source file, a background job processes it in batches, and the row and its files
/// are deleted after <see cref="ExpiresAt"/>. <see cref="ColumnMappingJson"/> maps target field
/// keys to source CSV header names.
/// </summary>
public sealed class CrmImport : BusinessEntity
{
    public CrmImport()
    {
    }

    public CrmImport(
        Guid organizationId,
        Guid requestedByUserId,
        string kind,
        string duplicateMode,
        string delimiter,
        string culture,
        string columnMappingJson,
        int totalRows,
        DateTime expiresAt)
        : base(organizationId)
    {
        RequestedByUserId = requestedByUserId;
        Kind = kind;
        DuplicateMode = duplicateMode;
        Delimiter = delimiter;
        Culture = culture;
        ColumnMappingJson = columnMappingJson;
        TotalRows = totalRows;
        ExpiresAt = expiresAt;
    }

    public Guid RequestedByUserId { get; set; }

    public string Kind { get; set; } = CrmImportKinds.Contacts;

    public string Status { get; set; } = CrmImportStatuses.Queued;

    public string DuplicateMode { get; set; } = CrmImportDuplicateModes.Skip;

    public string Delimiter { get; set; } = CrmImportDelimiters.Comma;

    /// <summary>Request UI culture captured at start time, used for localized error report messages.</summary>
    public string Culture { get; set; } = "en";

    public string ColumnMappingJson { get; set; } = CrmLimits.EmptyJsonObject;

    /// <summary>Server-generated source file name inside the import directory; never user input.</summary>
    public string SourceFileName { get; set; } = string.Empty;

    /// <summary>Server-generated error report file name, set when the completed import had failed rows.</summary>
    public string? ErrorReportFileName { get; set; }

    public int TotalRows { get; set; }

    public int ProcessedRows { get; set; }

    public int CreatedRows { get; set; }

    public int UpdatedRows { get; set; }

    public int SkippedRows { get; set; }

    public int FailedRows { get; set; }

    public string? ErrorCode { get; set; }

    public DateTime? CompletedAt { get; set; }

    public DateTime ExpiresAt { get; set; }
}
