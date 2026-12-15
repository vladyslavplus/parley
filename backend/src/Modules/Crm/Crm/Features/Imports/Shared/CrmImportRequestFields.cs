namespace Parley.Crm.Features.Imports.Shared;

/// <summary>JSON property names of the import request body, used as validation field names.</summary>
public static class CrmImportRequestFields
{
    public const string CsvText = "csvText";

    public const string Delimiter = "delimiter";

    public const string ColumnMapping = "columnMapping";

    public const string DuplicateMode = "duplicateMode";
}
