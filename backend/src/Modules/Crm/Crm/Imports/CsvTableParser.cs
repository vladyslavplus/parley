using System.Text;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Domain.Imports;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Imports;

/// <summary>
/// RFC 4180 CSV parser for contact and order imports. Handles a UTF-8 BOM, CRLF/LF/CR line
/// endings, quoted fields with escaped quotes, configurable delimiters and size/row bounds.
/// </summary>
public static class CsvTableParser
{
    private const char Utf8Bom = '\uFEFF';

    private const char Quote = '"';

    private static readonly char[] LineBreaks = ['\r', '\n'];

    public static Result<CsvTable> Parse(string? csvText, string delimiter, int maxBytes, int maxRows)
    {
        if (!CrmImportDelimiters.IsValid(delimiter))
        {
            return Result<CsvTable>.Failure(Error.Validation(CrmErrorCodes.ImportDelimiterInvalid));
        }

        if (string.IsNullOrWhiteSpace(csvText))
        {
            return Result<CsvTable>.Failure(Error.Validation(CrmErrorCodes.ImportEmpty));
        }

        if (Encoding.UTF8.GetByteCount(csvText) > maxBytes)
        {
            return Result<CsvTable>.Failure(Error.Validation(CrmErrorCodes.ImportTooLarge));
        }

        var text = csvText[0] == Utf8Bom ? csvText[1..] : csvText;
        if (string.IsNullOrWhiteSpace(text))
        {
            return Result<CsvTable>.Failure(Error.Validation(CrmErrorCodes.ImportEmpty));
        }

        var parsed = ParseRecords(text, delimiter[0]);
        if (!parsed.IsSuccess)
        {
            return Result<CsvTable>.Failure(parsed.Error!);
        }

        var records = parsed.Value!;
        var headerRecord = records.FirstOrDefault(record => !IsBlank(record));
        if (headerRecord is null)
        {
            return Result<CsvTable>.Failure(Error.Validation(CrmErrorCodes.ImportHeaderMissing));
        }

        var headers = headerRecord.Select(header => header.Trim()).ToList();
        if (headers.Count == 0 || headers.All(string.IsNullOrEmpty))
        {
            return Result<CsvTable>.Failure(Error.Validation(CrmErrorCodes.ImportHeaderMissing));
        }

        if (headers.Any(string.IsNullOrEmpty))
        {
            return Result<CsvTable>.Failure(Error.Validation(CrmErrorCodes.ImportHeaderEmpty));
        }

        if (headers.Distinct(StringComparer.OrdinalIgnoreCase).Count() != headers.Count)
        {
            return Result<CsvTable>.Failure(Error.Validation(CrmErrorCodes.ImportHeaderDuplicate));
        }

        var rows = new List<CsvRow>();
        foreach (var record in records.SkipWhile(record => !ReferenceEquals(record, headerRecord)).Skip(1))
        {
            if (IsBlank(record))
            {
                continue;
            }

            if (record.Count > headers.Count)
            {
                return Result<CsvTable>.Failure(Error.Validation(CrmErrorCodes.ImportMalformed));
            }

            if (rows.Count >= maxRows)
            {
                return Result<CsvTable>.Failure(Error.Validation(CrmErrorCodes.ImportTooManyRows));
            }

            var cells = new List<string>(headers.Count);
            cells.AddRange(record);
            while (cells.Count < headers.Count)
            {
                cells.Add(string.Empty);
            }

            rows.Add(new CsvRow(rows.Count + 2, cells));
        }

        return Result<CsvTable>.Success(new CsvTable(headers, rows));
    }

    private static Result<List<List<string>>> ParseRecords(string text, char delimiter)
    {
        var records = new List<List<string>>();
        var index = 0;
        while (index < text.Length)
        {
            var cells = new List<string>();
            var field = new StringBuilder();
            var inQuotes = false;
            var fieldStarted = false;
            var recordEnded = false;
            while (index < text.Length && !recordEnded)
            {
                var current = text[index];
                if (inQuotes)
                {
                    if (current == Quote)
                    {
                        if (index + 1 < text.Length && text[index + 1] == Quote)
                        {
                            field.Append(Quote);
                            index += 2;
                        }
                        else
                        {
                            inQuotes = false;
                            index++;
                            if (index < text.Length && text[index] != delimiter && Array.IndexOf(LineBreaks, text[index]) < 0)
                            {
                                return Result<List<List<string>>>.Failure(Error.Validation(CrmErrorCodes.ImportMalformed));
                            }
                        }
                    }
                    else
                    {
                        field.Append(current);
                        index++;
                    }
                }
                else if (current == Quote && field.Length == 0 && !fieldStarted)
                {
                    inQuotes = true;
                    fieldStarted = true;
                    index++;
                }
                else if (current == delimiter)
                {
                    cells.Add(field.ToString());
                    field.Clear();
                    fieldStarted = false;
                    index++;
                }
                else if (current == '\r')
                {
                    index += index + 1 < text.Length && text[index + 1] == '\n' ? 2 : 1;
                    recordEnded = true;
                }
                else if (current == '\n')
                {
                    index++;
                    recordEnded = true;
                }
                else
                {
                    field.Append(current);
                    fieldStarted = true;
                    index++;
                }
            }

            if (inQuotes)
            {
                return Result<List<List<string>>>.Failure(Error.Validation(CrmErrorCodes.ImportUnclosedQuote));
            }

            cells.Add(field.ToString());
            records.Add(cells);
        }

        return Result<List<List<string>>>.Success(records);
    }

    private static bool IsBlank(IReadOnlyList<string> record) => record.All(cell => string.IsNullOrWhiteSpace(cell));
}
