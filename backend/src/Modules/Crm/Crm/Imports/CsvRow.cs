namespace Parley.Crm.Imports;

/// <summary>One CSV data row with its spreadsheet-style row number (header row is 1).</summary>
public sealed record CsvRow(int RowNumber, IReadOnlyList<string> Cells);
