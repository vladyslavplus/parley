using System.Globalization;
using System.Text.RegularExpressions;
using Parley.Campaigns.Domain.Segments;
using Parley.Crm.Contracts.Audience;

namespace Parley.Campaigns.Features.Segments.Shared;

/// <summary>Value shape and operator compatibility rules of segment custom field filters.</summary>
public static class SegmentCustomFieldRules
{
    /// <summary>Custom field keys are lowercase identifiers so they can be JSON keys and filter references.</summary>
    public const string KeyPattern = "^[a-z][a-z0-9_]*$";

    /// <summary>Calendar date format of date custom field values.</summary>
    public const string DateFormat = "yyyy-MM-dd";

    public static bool IsValidKey(string? key) =>
        key is not null && Regex.IsMatch(key, KeyPattern, RegexOptions.CultureInvariant);

    public static bool IsOperatorSupported(string? fieldType, string? operation) => fieldType switch
    {
        CrmCustomFieldTypes.Text => operation is SegmentCustomFieldOperators.Eq
            or SegmentCustomFieldOperators.Neq
            or SegmentCustomFieldOperators.Contains
            or SegmentCustomFieldOperators.IsSet
            or SegmentCustomFieldOperators.IsNotSet,
        CrmCustomFieldTypes.Number or CrmCustomFieldTypes.Date => operation is SegmentCustomFieldOperators.Eq
            or SegmentCustomFieldOperators.Neq
            or SegmentCustomFieldOperators.Gt
            or SegmentCustomFieldOperators.Gte
            or SegmentCustomFieldOperators.Lt
            or SegmentCustomFieldOperators.Lte
            or SegmentCustomFieldOperators.IsSet
            or SegmentCustomFieldOperators.IsNotSet,
        CrmCustomFieldTypes.Boolean or CrmCustomFieldTypes.Select => operation is SegmentCustomFieldOperators.Eq
            or SegmentCustomFieldOperators.Neq
            or SegmentCustomFieldOperators.IsSet
            or SegmentCustomFieldOperators.IsNotSet,
        _ => false,
    };

    public static bool IsValidValue(string? fieldType, IReadOnlyList<string> options, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return fieldType switch
        {
            CrmCustomFieldTypes.Text => true,
            CrmCustomFieldTypes.Number => decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out _),
            CrmCustomFieldTypes.Date => DateOnly.TryParseExact(
                value,
                DateFormat,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out _),
            CrmCustomFieldTypes.Boolean => string.Equals(value, "true", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "false", StringComparison.OrdinalIgnoreCase),
            CrmCustomFieldTypes.Select => options.Contains(value, StringComparer.Ordinal),
            _ => false,
        };
    }
}
