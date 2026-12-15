using Parley.Crm.Domain.CustomFields;

namespace Parley.Crm.Imports;

/// <summary>
/// A validated import request: parsed CSV table, normalized column mapping and the active custom
/// field definitions needed to parse and validate contact rows. Shared by preview and job runs.
/// </summary>
public sealed class CrmImportPlan
{
    private readonly IReadOnlyDictionary<string, int> _fieldIndexes;

    public CrmImportPlan(
        string kind,
        string delimiter,
        string duplicateMode,
        CsvTable table,
        IReadOnlyDictionary<string, string> columnMapping,
        IReadOnlyDictionary<string, int> fieldIndexes,
        IReadOnlyList<string> mappedFields,
        IReadOnlyList<CustomFieldDefinition> customFieldDefinitions)
    {
        Kind = kind;
        Delimiter = delimiter;
        DuplicateMode = duplicateMode;
        Table = table;
        ColumnMapping = columnMapping;
        _fieldIndexes = fieldIndexes;
        MappedFields = mappedFields;
        CustomFieldDefinitions = customFieldDefinitions;
        CustomFieldDefinitionsByKey = customFieldDefinitions.ToDictionary(definition => definition.Key, StringComparer.Ordinal);
    }

    public string Kind { get; }

    public string Delimiter { get; }

    public string DuplicateMode { get; }

    public CsvTable Table { get; }

    /// <summary>Normalized mapping: target field key to the canonical CSV header name.</summary>
    public IReadOnlyDictionary<string, string> ColumnMapping { get; }

    /// <summary>Mapped target field keys in mapping order.</summary>
    public IReadOnlyList<string> MappedFields { get; }

    public IReadOnlyList<CustomFieldDefinition> CustomFieldDefinitions { get; }

    public IReadOnlyDictionary<string, CustomFieldDefinition> CustomFieldDefinitionsByKey { get; }

    public bool IsMapped(string field) => _fieldIndexes.ContainsKey(field);

    public string Cell(CsvRow row, string field) =>
        _fieldIndexes.TryGetValue(field, out var index) && index < row.Cells.Count
            ? row.Cells[index].Trim()
            : string.Empty;

    public Dictionary<string, string> ReadValues(CsvRow row)
    {
        var values = new Dictionary<string, string>(MappedFields.Count, StringComparer.Ordinal);
        foreach (var field in MappedFields)
        {
            values[field] = Cell(row, field);
        }

        return values;
    }
}
