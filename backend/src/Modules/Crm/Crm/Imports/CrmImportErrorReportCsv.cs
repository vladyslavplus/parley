using System.Globalization;
using System.Text;
using Parley.Crm.Exports;

namespace Parley.Crm.Imports;

/// <summary>
/// Formats and writes the error report CSV: <c>row_number,field,error_code,message,raw_identifier</c>.
/// Every cell goes through <see cref="CsvCell.Format"/> so spreadsheet formula injection is neutralized.
/// </summary>
public static class CrmImportErrorReportCsv
{
    private const int FileBufferSize = 64 * 1024;

    private const string FieldSeparator = ",";

    private const string RowNumberColumn = "row_number";

    private const string FieldColumn = "field";

    private const string ErrorCodeColumn = "error_code";

    private const string MessageColumn = "message";

    private const string RawIdentifierColumn = "raw_identifier";

    public static string Header { get; } = string.Join(
        FieldSeparator,
        [RowNumberColumn, FieldColumn, ErrorCodeColumn, MessageColumn, RawIdentifierColumn]);

    public static string FormatRow(CrmImportErrorEntry entry, string? cultureName) => string.Join(
        FieldSeparator,
        [
            CsvCell.Format(entry.RowNumber.ToString(CultureInfo.InvariantCulture)),
            CsvCell.Format(entry.Field),
            CsvCell.Format(entry.ErrorCode),
            CsvCell.Format(CrmImportErrorTexts.Get(entry.ErrorCode, cultureName)),
            CsvCell.Format(entry.RawIdentifier),
        ]);

    public static async Task WriteAsync(
        string path,
        IReadOnlyList<CrmImportErrorEntry> entries,
        string? cultureName,
        CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, FileBufferSize, useAsync: true);
        await using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        await writer.WriteLineAsync(Header.AsMemory(), cancellationToken);
        foreach (var entry in entries.OrderBy(entry => entry.RowNumber))
        {
            await writer.WriteLineAsync(FormatRow(entry, cultureName).AsMemory(), cancellationToken);
        }

        await writer.FlushAsync(cancellationToken);
    }
}
