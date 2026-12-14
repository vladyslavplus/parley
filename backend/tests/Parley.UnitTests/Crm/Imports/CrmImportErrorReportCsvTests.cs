using System.Text;
using AwesomeAssertions;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Imports;
using Xunit;

namespace Parley.UnitTests.Crm.Imports;

/// <summary>The error report CSV neutralizes formula triggers in every text column and writes a UTF-8 BOM.</summary>
public sealed class CrmImportErrorReportCsvTests
{
    private static readonly string[] Triggers = ["=", "+", "-", "@", "\t", "＝", "＋", "－", "＠"];

    [Fact]
    public void FormatRow_NeutralizesEveryFormulaTriggerInEveryTextColumn()
    {
        foreach (var trigger in Triggers)
        {
            var entry = new CrmImportErrorEntry(
                RowNumber: 2,
                Field: trigger + "field",
                ErrorCode: trigger + "code",
                RawIdentifier: trigger + "identifier");

            var row = CrmImportErrorReportCsv.FormatRow(entry, "en");
            var cells = row.Split(',');

            cells.Should().HaveCount(5);
            cells[0].Should().Be("2");
            cells[1].Should().StartWith("'");
            cells[2].Should().StartWith("'");
            cells[3].Should().StartWith("'");
            cells[4].Should().StartWith("'");
        }
    }

    [Fact]
    public void FormatRow_QuotesCellsWithSeparatorsAndQuotes()
    {
        var entry = new CrmImportErrorEntry(2, "email", CrmErrorCodes.ImportEmailInvalid, "a,b\"c");

        var row = CrmImportErrorReportCsv.FormatRow(entry, "en");

        row.Should().StartWith("2,email,crm.import.email_invalid,The email address is not valid.,");
        row.Should().EndWith(",\"a,b\"\"c\"");
    }

    [Fact]
    public async Task WriteAsync_WritesBomHeaderAndLocalizedMessage()
    {
        var path = Path.Combine(Path.GetTempPath(), $"parley-import-error-{Guid.CreateVersion7():N}.csv");
        try
        {
            var entry = new CrmImportErrorEntry(2, "first_name", CrmErrorCodes.ImportFieldRequired, "=formula");

            await CrmImportErrorReportCsv.WriteAsync(path, [entry], "uk", TestContext.Current.CancellationToken);

            var bytes = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
            bytes.Take(3).Should().Equal(0xEF, 0xBB, 0xBF);
            var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            lines[0].Should().Be("row_number,field,error_code,message,raw_identifier");
            lines[1].Should().Contain("'=formula");
            lines[1].Should().Contain("Це поле обов'язкове.");
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
