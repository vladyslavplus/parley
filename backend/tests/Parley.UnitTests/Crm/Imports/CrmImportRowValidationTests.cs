using System.Text.Json;
using AwesomeAssertions;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Domain.CustomFields;
using Parley.Crm.Domain.Imports;
using Parley.Crm.Imports;
using Parley.Crm.Shared;
using Xunit;

namespace Parley.UnitTests.Crm.Imports;

/// <summary>Row validation rules shared by preview and the background job for contacts and orders.</summary>
public sealed class CrmImportRowValidationTests
{
    private const int FutureMinutes = 5;
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan FutureTolerance = TimeSpan.FromMinutes(FutureMinutes);

    [Fact]
    public void Contact_ValidRow_NormalizesEmailAndCountry()
    {
        var fields = new Dictionary<string, string>
        {
            [CrmImportFields.FirstName] = " Olena ",
            [CrmImportFields.LastName] = "Kovalenko",
            [CrmImportFields.Email] = "Olena@Example.Test",
            [CrmImportFields.Country] = "ua",
            [CrmImportFields.ExternalRef] = " ext-1 ",
        };

        var result = CrmImportRowValidation.ValidateContact(fields, Definitions());

        result.Errors.Should().BeEmpty();
        var values = result.Values!;
        values.FirstName.Should().Be("Olena");
        values.EmailNormalized.Should().Be("olena@example.test");
        values.Country.Should().Be("UA");
        values.ExternalRef.Should().Be("ext-1");
    }

    [Theory]
    [InlineData(CrmImportFields.FirstName, "", CrmErrorCodes.ImportFieldRequired)]
    [InlineData(CrmImportFields.FirstName, "Olena,", CrmErrorCodes.ImportFieldTooLong)]
    [InlineData(CrmImportFields.Email, "not-an-email", CrmErrorCodes.ImportEmailInvalid)]
    [InlineData(CrmImportFields.Country, "UKR", CrmErrorCodes.ImportCountryInvalid)]
    [InlineData(CrmImportFields.Country, "U1", CrmErrorCodes.ImportCountryInvalid)]
    public void Contact_InvalidField_IsReported(string field, string value, string expectedCode)
    {
        var fields = new Dictionary<string, string> { [CrmImportFields.FirstName] = "Olena" };
        fields[field] = value == "Olena," ? new string('a', CrmLimits.PersonNameMaximumLength + 1) : value;

        var result = CrmImportRowValidation.ValidateContact(fields, Definitions());

        result.Errors.Should().Contain(error => error.Field == field && error.Code == expectedCode);
    }

    [Fact]
    public void Contact_CustomFieldTypesAreValidated()
    {
        var definitions = new Dictionary<string, CustomFieldDefinition>(StringComparer.Ordinal)
        {
            ["score"] = Definition("score", CustomFieldTypes.Number),
            ["renewal"] = Definition("renewal", CustomFieldTypes.Date),
            ["vip"] = Definition("vip", CustomFieldTypes.Boolean),
            ["segment"] = Definition("segment", CustomFieldTypes.Select, options: "[\"smb\",\"enterprise\"]"),
            ["note"] = Definition("note", CustomFieldTypes.Text),
        };
        var fields = new Dictionary<string, string>
        {
            [CrmImportFields.FirstName] = "Olena",
            ["custom_field:score"] = "12.5",
            ["custom_field:renewal"] = "2027-01-15",
            ["custom_field:vip"] = "yes",
            ["custom_field:segment"] = "smb",
            ["custom_field:note"] = "Hello",
        };

        var valid = CrmImportRowValidation.ValidateContact(fields, definitions);
        valid.Errors.Should().BeEmpty();
        valid.Values!.CustomFields["score"].GetDecimal().Should().Be(12.5m);
        valid.Values.CustomFields["renewal"].GetString().Should().Be("2027-01-15");
        valid.Values.CustomFields["vip"].GetBoolean().Should().BeTrue();
        valid.Values.CustomFields["segment"].GetString().Should().Be("smb");
        valid.Values.CustomFields["note"].GetString().Should().Be("Hello");

        var invalidFields = new Dictionary<string, string>
        {
            [CrmImportFields.FirstName] = "Olena",
            ["custom_field:score"] = "abc",
            ["custom_field:renewal"] = "15/01/2027",
            ["custom_field:vip"] = "maybe",
            ["custom_field:segment"] = "retail",
            ["custom_field:note"] = new string('x', CrmLimits.CustomFieldTextMaximumLength + 1),
        };
        var invalid = CrmImportRowValidation.ValidateContact(invalidFields, definitions);

        invalid.Values.Should().BeNull();
        invalid.Errors.Select(error => error.Code).Should().BeEquivalentTo(
        [
            CrmErrorCodes.CustomFieldTypeMismatch,
            CrmErrorCodes.CustomFieldValueInvalid,
            CrmErrorCodes.CustomFieldTypeMismatch,
            CrmErrorCodes.CustomFieldOptionInvalid,
            CrmErrorCodes.CustomFieldTextTooLong,
        ]);
    }

    [Fact]
    public void Contact_MissingRequiredCustomField_FailsCreateMerge()
    {
        var definition = Definition("score", CustomFieldTypes.Number, isRequired: true);

        var result = CrmImportRowValidation.MergeCustomFieldsForCreate([definition], new Dictionary<string, JsonElement>());

        result.IsSuccess.Should().BeFalse();
        result.Error!.FieldErrors!.Should().ContainSingle()
            .Which.Code.Should().Be(CrmErrorCodes.CustomFieldRequired);
    }

    [Fact]
    public void Order_ValidRow_ParsesAmountsDatesAndContact()
    {
        var fields = new Dictionary<string, string>
        {
            [CrmImportFields.ExternalRef] = "INV-1",
            [CrmImportFields.OrderedAt] = "2026-12-13",
            [CrmImportFields.TotalAmount] = "125.50",
            [CrmImportFields.LineCount] = "3",
            [CrmImportFields.IsCancellation] = "no",
            [CrmImportFields.ContactEmail] = "Buyer@Example.Test",
        };

        var result = CrmImportRowValidation.ValidateOrder(fields, Now, FutureTolerance);

        result.Errors.Should().BeEmpty();
        var values = result.Values!;
        values.ExternalRef.Should().Be("INV-1");
        values.OrderedAtUtc.Should().Be(new DateTime(2026, 12, 13, 0, 0, 0, DateTimeKind.Utc));
        values.OrderedAtUtc.Kind.Should().Be(DateTimeKind.Utc);
        values.TotalAmount.Should().Be(125.50m);
        values.LineCount.Should().Be(3);
        values.IsCancellation.Should().BeFalse();
        values.ContactEmailNormalized.Should().Be("buyer@example.test");
    }

    [Fact]
    public void Order_OffsetDateIsConvertedToUtc_AndDefaultsApply()
    {
        var fields = new Dictionary<string, string>
        {
            [CrmImportFields.ExternalRef] = "INV-2",
            [CrmImportFields.OrderedAt] = "2026-12-13T23:30:00+02:00",
            [CrmImportFields.TotalAmount] = "-10.00",
            [CrmImportFields.IsCancellation] = "true",
            [CrmImportFields.ContactExternalRef] = "ext-1",
        };

        var result = CrmImportRowValidation.ValidateOrder(fields, Now, FutureTolerance);

        result.Errors.Should().BeEmpty();
        result.Values!.OrderedAtUtc.Should().Be(new DateTime(2026, 12, 13, 21, 30, 0, DateTimeKind.Utc));
        result.Values.LineCount.Should().Be(1);
        result.Values.IsCancellation.Should().BeTrue();
    }

    [Theory]
    [InlineData(CrmImportFields.ExternalRef, "", CrmErrorCodes.ImportFieldRequired)]
    [InlineData(CrmImportFields.OrderedAt, "", CrmErrorCodes.ImportFieldRequired)]
    [InlineData(CrmImportFields.OrderedAt, "2026-12-13T10:00:00", CrmErrorCodes.ImportDateInvalid)]
    [InlineData(CrmImportFields.OrderedAt, "13/12/2026", CrmErrorCodes.ImportDateInvalid)]
    [InlineData(CrmImportFields.OrderedAt, "2026-12-14T12:06:00Z", CrmErrorCodes.ImportDateInFuture)]
    [InlineData(CrmImportFields.TotalAmount, "", CrmErrorCodes.ImportFieldRequired)]
    [InlineData(CrmImportFields.TotalAmount, "abc", CrmErrorCodes.ImportAmountInvalid)]
    [InlineData(CrmImportFields.TotalAmount, "1.005", CrmErrorCodes.ImportAmountScale)]
    [InlineData(CrmImportFields.TotalAmount, "0", CrmErrorCodes.ImportCancellationSign)]
    [InlineData(CrmImportFields.LineCount, "0", CrmErrorCodes.ImportLineCountInvalid)]
    [InlineData(CrmImportFields.LineCount, "10001", CrmErrorCodes.ImportLineCountInvalid)]
    [InlineData(CrmImportFields.IsCancellation, "maybe", CrmErrorCodes.ImportBooleanInvalid)]
    public void Order_InvalidField_IsReported(string field, string value, string expectedCode)
    {
        var fields = ValidOrderFields();
        fields[field] = value;

        var result = CrmImportRowValidation.ValidateOrder(fields, Now, FutureTolerance);

        result.Errors.Should().Contain(error => error.Field == field && error.Code == expectedCode);
    }

    [Fact]
    public void Order_AmountAboveMaximum_IsReported()
    {
        var fields = ValidOrderFields();
        fields[CrmImportFields.TotalAmount] = "1000000000000.00";

        var result = CrmImportRowValidation.ValidateOrder(fields, Now, FutureTolerance);

        result.Errors.Should().Contain(error => error.Code == CrmErrorCodes.ImportAmountInvalid);
    }

    [Fact]
    public void Order_CancellationWithPositiveAmount_IsReported()
    {
        var fields = ValidOrderFields();
        fields[CrmImportFields.IsCancellation] = "1";
        fields[CrmImportFields.TotalAmount] = "10.00";

        var result = CrmImportRowValidation.ValidateOrder(fields, Now, FutureTolerance);

        result.Errors.Should().ContainSingle(error => error.Code == CrmErrorCodes.ImportCancellationSign);
    }

    [Fact]
    public void Order_MissingContactReference_IsReportedPerRowAndAtMapping()
    {
        var fields = ValidOrderFields();
        fields.Remove(CrmImportFields.ContactExternalRef);
        fields.Remove(CrmImportFields.ContactEmail);

        var row = CrmImportRowValidation.ValidateOrder(fields, Now, FutureTolerance);

        row.Errors.Should().Contain(error => error.Code == CrmErrorCodes.ImportContactRequired);
    }

    [Fact]
    public void Order_MappedContactReferenceWithBlankValue_IsReportedPerRow()
    {
        var fields = ValidOrderFields();
        fields[CrmImportFields.ContactExternalRef] = " ";

        var result = CrmImportRowValidation.ValidateOrder(fields, Now, FutureTolerance);

        result.Errors.Should().ContainSingle(error =>
            error.Field == CrmImportFields.ContactExternalRef && error.Code == CrmErrorCodes.ImportContactRequired);
    }

    private static Dictionary<string, string> ValidOrderFields() => new()
    {
        [CrmImportFields.ExternalRef] = "INV-1",
        [CrmImportFields.OrderedAt] = "2026-12-13T10:00:00Z",
        [CrmImportFields.TotalAmount] = "10.00",
        [CrmImportFields.ContactExternalRef] = "ext-1",
    };

    private static Dictionary<string, CustomFieldDefinition> Definitions() => new(StringComparer.Ordinal);

    private static CustomFieldDefinition Definition(string key, string fieldType, bool isRequired = false, string options = "[]") => new()
    {
        Key = key,
        EntityType = CustomFieldEntityTypes.Contact,
        FieldType = fieldType,
        Label = key,
        IsRequired = isRequired,
        Options = options,
        Position = 0,
    };
}
