using System.Globalization;
using System.Text.Json;
using FluentValidation;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Domain.CustomFields;
using Parley.Crm.Domain.Imports;
using Parley.Crm.Shared;
using Parley.Crm.Shared.CustomFields;
using Parley.Crm.Shared.Text;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Imports;

/// <summary>
/// Pure per-row field validation for contact and order imports: required fields, bounds, formats,
/// order amounts and dates, and custom field values. Shared by preview and the background job.
/// </summary>
public static class CrmImportRowValidation
{
    private const string OrderedAtFormat = "yyyy-MM-dd";

    private const string DateFormat = CustomFieldRules.DateFormat;

    private static readonly EmailFormatValidator EmailValidator = new();

    public static ContactImportRowValidation ValidateContact(
        IReadOnlyDictionary<string, string> fields,
        IReadOnlyDictionary<string, CustomFieldDefinition> definitions)
    {
        var errors = new List<FieldError>();

        var firstName = TextValues.Required(Cell(fields, CrmImportFields.FirstName));
        if (firstName.Length == 0)
        {
            errors.Add(new FieldError(CrmImportFields.FirstName, CrmErrorCodes.ImportFieldRequired));
        }
        else if (firstName.Length > CrmLimits.PersonNameMaximumLength)
        {
            errors.Add(new FieldError(CrmImportFields.FirstName, CrmErrorCodes.ImportFieldTooLong));
        }

        var lastName = ValidateOptionalText(fields, CrmImportFields.LastName, CrmLimits.PersonNameMaximumLength, errors);
        var phone = ValidateOptionalText(fields, CrmImportFields.Phone, CrmLimits.PhoneMaximumLength, errors);
        var jobTitle = ValidateOptionalText(fields, CrmImportFields.JobTitle, CrmLimits.JobTitleMaximumLength, errors);
        var city = ValidateOptionalText(fields, CrmImportFields.City, CrmLimits.CityMaximumLength, errors);
        var externalRef = ValidateOptionalText(fields, CrmImportFields.ExternalRef, CrmLimits.ExternalRefMaximumLength, errors);

        var rawEmail = TextValues.Optional(Cell(fields, CrmImportFields.Email));
        string? emailNormalized = null;
        if (rawEmail is not null)
        {
            if (rawEmail.Length > CrmLimits.EmailMaximumLength)
            {
                errors.Add(new FieldError(CrmImportFields.Email, CrmErrorCodes.ImportFieldTooLong));
            }
            else if (!EmailValidator.Validate(rawEmail).IsValid)
            {
                errors.Add(new FieldError(CrmImportFields.Email, CrmErrorCodes.ImportEmailInvalid));
            }
            else
            {
                emailNormalized = rawEmail.ToLowerInvariant();
            }
        }

        var rawCountry = TextValues.Optional(Cell(fields, CrmImportFields.Country));
        string? country = null;
        if (rawCountry is not null)
        {
            if (rawCountry.Length != CrmLimits.CountryCodeLength || !rawCountry.All(char.IsAsciiLetter))
            {
                errors.Add(new FieldError(CrmImportFields.Country, CrmErrorCodes.ImportCountryInvalid));
            }
            else
            {
                country = rawCountry.ToUpperInvariant();
            }
        }

        var customFields = ParseCustomFields(fields, definitions, errors);
        if (errors.Count > 0)
        {
            return new ContactImportRowValidation(null, errors);
        }

        return new ContactImportRowValidation(
            new ContactImportRowValues(
                firstName,
                lastName,
                rawEmail,
                emailNormalized,
                phone,
                jobTitle,
                country,
                city,
                externalRef,
                customFields),
            errors);
    }

    public static Result<string> MergeCustomFieldsForCreate(
        IReadOnlyList<CustomFieldDefinition> definitions,
        IReadOnlyDictionary<string, JsonElement> provided) =>
        CustomFieldValues.Merge(definitions, provided, CrmLimits.EmptyJsonObject);

    public static Result<string> MergeCustomFieldsForUpdate(
        IReadOnlyList<CustomFieldDefinition> definitions,
        string existingJson,
        IReadOnlyDictionary<string, JsonElement> provided)
    {
        if (provided.Count == 0)
        {
            return Result<string>.Success(existingJson);
        }

        var activeKeys = definitions.Select(definition => definition.Key).ToHashSet(StringComparer.Ordinal);
        var merged = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var (key, value) in CustomFieldValues.ToMap(existingJson))
        {
            if (activeKeys.Contains(key))
            {
                merged[key] = value;
            }
        }

        foreach (var (key, value) in provided)
        {
            merged[key] = value;
        }

        return CustomFieldValues.Merge(definitions, merged, existingJson);
    }

    public static OrderImportRowValidation ValidateOrder(
        IReadOnlyDictionary<string, string> fields,
        DateTimeOffset now,
        TimeSpan futureTolerance)
    {
        var errors = new List<FieldError>();

        var externalRef = Cell(fields, CrmImportFields.ExternalRef);
        if (externalRef.Length == 0)
        {
            errors.Add(new FieldError(CrmImportFields.ExternalRef, CrmErrorCodes.ImportFieldRequired));
        }
        else if (externalRef.Length > CrmLimits.ExternalRefMaximumLength)
        {
            errors.Add(new FieldError(CrmImportFields.ExternalRef, CrmErrorCodes.ImportFieldTooLong));
        }

        var rawOrderedAt = Cell(fields, CrmImportFields.OrderedAt);
        DateTime? orderedAtUtc = null;
        if (rawOrderedAt.Length == 0)
        {
            errors.Add(new FieldError(CrmImportFields.OrderedAt, CrmErrorCodes.ImportFieldRequired));
        }
        else if (!TryParseOrderedAt(rawOrderedAt, out var orderedAt))
        {
            errors.Add(new FieldError(CrmImportFields.OrderedAt, CrmErrorCodes.ImportDateInvalid));
        }
        else if (orderedAt > now.Add(futureTolerance))
        {
            errors.Add(new FieldError(CrmImportFields.OrderedAt, CrmErrorCodes.ImportDateInFuture));
        }
        else
        {
            orderedAtUtc = orderedAt.UtcDateTime;
        }

        var rawIsCancellation = Cell(fields, CrmImportFields.IsCancellation);
        var isCancellation = false;
        var cancellationParsed = true;
        if (rawIsCancellation.Length > 0)
        {
            if (TryParseBoolean(rawIsCancellation, out var parsed))
            {
                isCancellation = parsed;
            }
            else
            {
                cancellationParsed = false;
                errors.Add(new FieldError(CrmImportFields.IsCancellation, CrmErrorCodes.ImportBooleanInvalid));
            }
        }

        var rawTotalAmount = Cell(fields, CrmImportFields.TotalAmount);
        decimal? totalAmount = null;
        if (rawTotalAmount.Length == 0)
        {
            errors.Add(new FieldError(CrmImportFields.TotalAmount, CrmErrorCodes.ImportFieldRequired));
        }
        else if (!decimal.TryParse(
                     rawTotalAmount,
                     NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                     CultureInfo.InvariantCulture,
                     out var amount))
        {
            errors.Add(new FieldError(CrmImportFields.TotalAmount, CrmErrorCodes.ImportAmountInvalid));
        }
        else if (decimal.Round(amount, CrmLimits.MoneyScale) != amount)
        {
            errors.Add(new FieldError(CrmImportFields.TotalAmount, CrmErrorCodes.ImportAmountScale));
        }
        else if (Math.Abs(amount) > CrmLimits.OrderTotalMaximum)
        {
            errors.Add(new FieldError(CrmImportFields.TotalAmount, CrmErrorCodes.ImportAmountInvalid));
        }
        else if (cancellationParsed && ((isCancellation && amount >= 0m) || (!isCancellation && amount <= 0m)))
        {
            errors.Add(new FieldError(CrmImportFields.TotalAmount, CrmErrorCodes.ImportCancellationSign));
        }
        else
        {
            totalAmount = amount;
        }

        var rawLineCount = Cell(fields, CrmImportFields.LineCount);
        var lineCount = 1;
        if (rawLineCount.Length > 0)
        {
            if (!int.TryParse(rawLineCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedLineCount)
                || parsedLineCount < 1
                || parsedLineCount > CrmLimits.OrderLineCountMaximum)
            {
                errors.Add(new FieldError(CrmImportFields.LineCount, CrmErrorCodes.ImportLineCountInvalid));
            }
            else
            {
                lineCount = parsedLineCount;
            }
        }

        var contactExternalRef = ValidateOptionalText(
            fields,
            CrmImportFields.ContactExternalRef,
            CrmLimits.ExternalRefMaximumLength,
            errors);
        var rawContactEmail = TextValues.Optional(Cell(fields, CrmImportFields.ContactEmail));
        string? contactEmailNormalized = null;
        if (rawContactEmail is not null)
        {
            if (rawContactEmail.Length > CrmLimits.EmailMaximumLength)
            {
                errors.Add(new FieldError(CrmImportFields.ContactEmail, CrmErrorCodes.ImportFieldTooLong));
            }
            else if (!EmailValidator.Validate(rawContactEmail).IsValid)
            {
                errors.Add(new FieldError(CrmImportFields.ContactEmail, CrmErrorCodes.ImportEmailInvalid));
            }
            else
            {
                contactEmailNormalized = rawContactEmail.ToLowerInvariant();
            }
        }

        if (contactExternalRef is null && rawContactEmail is null)
        {
            var field = fields.ContainsKey(CrmImportFields.ContactExternalRef)
                ? CrmImportFields.ContactExternalRef
                : CrmImportFields.ContactEmail;
            errors.Add(new FieldError(field, CrmErrorCodes.ImportContactRequired));
        }

        if (errors.Count > 0 || totalAmount is null || orderedAtUtc is null)
        {
            return new OrderImportRowValidation(null, errors);
        }

        return new OrderImportRowValidation(
            new OrderImportRowValues(
                externalRef,
                orderedAtUtc.Value,
                totalAmount.Value,
                lineCount,
                isCancellation,
                contactExternalRef,
                rawContactEmail,
                contactEmailNormalized),
            errors);
    }

    public static bool TryParseBoolean(string? value, out bool result)
    {
        switch (value?.Trim())
        {
            case { } normalized when normalized.Equals("true", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("1", StringComparison.Ordinal)
                || normalized.Equals("yes", StringComparison.OrdinalIgnoreCase):
                result = true;
                return true;
            case { } normalized when normalized.Equals("false", StringComparison.OrdinalIgnoreCase)
                || normalized.Equals("0", StringComparison.Ordinal)
                || normalized.Equals("no", StringComparison.OrdinalIgnoreCase):
                result = false;
                return true;
            default:
                result = false;
                return false;
        }
    }

    private static bool TryParseOrderedAt(string value, out DateTimeOffset result)
    {
        if (DateOnly.TryParseExact(value, OrderedAtFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            result = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));
            return true;
        }

        var separator = value.IndexOf('T');
        if (separator <= 0)
        {
            result = default;
            return false;
        }

        var zonePart = value[separator..];
        var hasOffset = zonePart.EndsWith("Z", StringComparison.OrdinalIgnoreCase)
            || zonePart.Contains('+', StringComparison.Ordinal)
            || zonePart.Contains('-', StringComparison.Ordinal);
        if (!hasOffset || !DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out result))
        {
            result = default;
            return false;
        }

        return true;
    }

    private static string? ValidateOptionalText(
        IReadOnlyDictionary<string, string> fields,
        string field,
        int maximumLength,
        ICollection<FieldError> errors)
    {
        var value = TextValues.Optional(Cell(fields, field));
        if (value is not null && value.Length > maximumLength)
        {
            errors.Add(new FieldError(field, CrmErrorCodes.ImportFieldTooLong));
            return null;
        }

        return value;
    }

    private static Dictionary<string, JsonElement> ParseCustomFields(
        IReadOnlyDictionary<string, string> fields,
        IReadOnlyDictionary<string, CustomFieldDefinition> definitions,
        ICollection<FieldError> errors)
    {
        var parsed = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var (field, raw) in fields)
        {
            if (!CrmImportFields.TryGetCustomFieldKey(field, out var key))
            {
                continue;
            }

            var value = raw.Trim();
            if (value.Length == 0)
            {
                continue;
            }

            if (!definitions.TryGetValue(key, out var definition))
            {
                errors.Add(new FieldError(field, CrmErrorCodes.CustomFieldUnknownKey));
                continue;
            }

            var error = ParseCustomFieldValue(definition, value, out var element);
            if (error is not null)
            {
                errors.Add(new FieldError(field, error));
                continue;
            }

            parsed[key] = element;
        }

        return parsed;
    }

    private static string? ParseCustomFieldValue(CustomFieldDefinition definition, string value, out JsonElement element)
    {
        element = default;
        switch (definition.FieldType)
        {
            case CustomFieldTypes.Text:
                if (value.Length > CrmLimits.CustomFieldTextMaximumLength)
                {
                    return CrmErrorCodes.CustomFieldTextTooLong;
                }

                element = JsonSerializer.SerializeToElement(value);
                return null;
            case CustomFieldTypes.Number:
                if (!decimal.TryParse(
                        value,
                        NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture,
                        out var number))
                {
                    return CrmErrorCodes.CustomFieldTypeMismatch;
                }

                element = JsonSerializer.SerializeToElement(number);
                return null;
            case CustomFieldTypes.Date:
                if (!DateOnly.TryParseExact(value, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                {
                    return CrmErrorCodes.CustomFieldValueInvalid;
                }

                element = JsonSerializer.SerializeToElement(value);
                return null;
            case CustomFieldTypes.Boolean:
                if (!TryParseBoolean(value, out var boolean))
                {
                    return CrmErrorCodes.CustomFieldTypeMismatch;
                }

                element = JsonSerializer.SerializeToElement(boolean);
                return null;
            case CustomFieldTypes.Select:
                var options = JsonSerializer.Deserialize<List<string>>(definition.Options) ?? [];
                if (!options.Contains(value, StringComparer.Ordinal))
                {
                    return CrmErrorCodes.CustomFieldOptionInvalid;
                }

                element = JsonSerializer.SerializeToElement(value);
                return null;
            default:
                return CrmErrorCodes.CustomFieldTypeMismatch;
        }
    }

    private static string Cell(IReadOnlyDictionary<string, string> fields, string field) =>
        fields.TryGetValue(field, out var value) ? value.Trim() : string.Empty;

    private sealed class EmailFormatValidator : AbstractValidator<string>
    {
        public EmailFormatValidator()
        {
            RuleFor(value => value).EmailAddress();
        }
    }
}
