using AwesomeAssertions;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Domain.Imports;
using Parley.Crm.Imports;
using Xunit;

namespace Parley.UnitTests.Crm.Imports;

/// <summary>RFC 4180 parsing: quotes, escaped quotes, BOM, line endings, delimiters, blank lines and bounds.</summary>
public sealed class CsvTableParserTests
{
    private const int MaxBytes = 1024 * 1024;
    private const int MaxRows = 100;

    [Fact]
    public void Parse_HandlesBomQuotesEscapedQuotesAndCrLf()
    {
        const string csv = "\uFEFFfirst_name,last_name,email\r\n\"Olena\",\"Kov\"\"alenko\",olena@example.test\r\n\"Kyiv, Ukraine\",,\r\n";

        var result = CsvTableParser.Parse(csv, CrmImportDelimiters.Comma, MaxBytes, MaxRows);

        result.IsSuccess.Should().BeTrue();
        var table = result.Value!;
        table.Headers.Should().Equal("first_name", "last_name", "email");
        table.Rows.Should().HaveCount(2);
        table.Rows[0].RowNumber.Should().Be(2);
        table.Rows[0].Cells.Should().Equal("Olena", "Kov\"alenko", "olena@example.test");
        table.Rows[1].RowNumber.Should().Be(3);
        table.Rows[1].Cells.Should().Equal("Kyiv, Ukraine", "", "");
    }

    [Fact]
    public void Parse_HandlesLfCrAndEverySupportedDelimiter()
    {
        CsvTableParser.Parse("a;b\n1;2\r3;4", CrmImportDelimiters.Semicolon, MaxBytes, MaxRows)
            .Value!.Rows.Should().HaveCount(2);
        var tabbed = CsvTableParser.Parse("a\tb\r\n1\t2", CrmImportDelimiters.Tab, MaxBytes, MaxRows);
        tabbed.Value!.Rows.Should().ContainSingle();
        tabbed.Value.Rows[0].RowNumber.Should().Be(2);
        tabbed.Value.Rows[0].Cells.Should().Equal("1", "2");
        var comma = CsvTableParser.Parse("a,b\n1,2\n", CrmImportDelimiters.Comma, MaxBytes, MaxRows);
        comma.Value!.Rows.Should().ContainSingle();
        comma.Value.Rows[0].Cells.Should().Equal("1", "2");
    }

    [Fact]
    public void Parse_SkipsCompletelyBlankLines()
    {
        const string csv = "first_name,email\n\n   ,  \nOlena,olena@example.test\n\n";

        var result = CsvTableParser.Parse(csv, CrmImportDelimiters.Comma, MaxBytes, MaxRows);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Rows.Should().ContainSingle().Which.Cells.Should().Equal("Olena", "olena@example.test");
    }

    [Fact]
    public void Parse_RejectsUnclosedQuotes()
    {
        var result = CsvTableParser.Parse("first_name\n\"Olena", CrmImportDelimiters.Comma, MaxBytes, MaxRows);

        result.IsSuccess.Should().BeFalse();
        result.Error!.Code.Should().Be(CrmErrorCodes.ImportUnclosedQuote);
    }

    [Fact]
    public void Parse_EnforcesRowLimit()
    {
        const string csv = "first_name\nOlena\nPetro\nIvan";

        var allowed = CsvTableParser.Parse(csv, CrmImportDelimiters.Comma, MaxBytes, maxRows: 3);
        var exceeded = CsvTableParser.Parse(csv, CrmImportDelimiters.Comma, MaxBytes, maxRows: 2);

        allowed.IsSuccess.Should().BeTrue();
        allowed.Value!.Rows.Should().HaveCount(3);
        exceeded.IsSuccess.Should().BeFalse();
        exceeded.Error!.Code.Should().Be(CrmErrorCodes.ImportTooManyRows);
    }

    [Fact]
    public void Parse_EnforcesByteLimit()
    {
        var result = CsvTableParser.Parse("first_name\nOlena", CrmImportDelimiters.Comma, maxBytes: 5, MaxRows);

        result.IsSuccess.Should().BeFalse();
        result.Error!.Code.Should().Be(CrmErrorCodes.ImportTooLarge);
    }

    [Theory]
    [InlineData("", CrmErrorCodes.ImportEmpty)]
    [InlineData("   \n\t", CrmErrorCodes.ImportEmpty)]
    [InlineData(",\n", CrmErrorCodes.ImportHeaderMissing)]
    [InlineData("first_name,\nOlena\n", CrmErrorCodes.ImportHeaderEmpty)]
    [InlineData("first_name,First_Name\nOlena,Olena\n", CrmErrorCodes.ImportHeaderDuplicate)]
    public void Parse_RejectsEmptyCsvAndBadHeaders(string csv, string expectedCode)
    {
        var result = CsvTableParser.Parse(csv, CrmImportDelimiters.Comma, MaxBytes, MaxRows);

        result.IsSuccess.Should().BeFalse();
        result.Error!.Code.Should().Be(expectedCode);
    }
}
