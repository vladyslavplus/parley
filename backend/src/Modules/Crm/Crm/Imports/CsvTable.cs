namespace Parley.Crm.Imports;

/// <summary>Parsed CSV header and data rows.</summary>
public sealed record CsvTable(IReadOnlyList<string> Headers, IReadOnlyList<CsvRow> Rows);
