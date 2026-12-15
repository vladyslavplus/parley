namespace Parley.Crm.Imports;

/// <summary>One row problem of an import, written to the error report CSV.</summary>
public sealed record CrmImportErrorEntry(int RowNumber, string Field, string ErrorCode, string RawIdentifier);
