namespace Parley.Crm.Domain.Imports;

/// <summary>Target field keys of an import column mapping and the source headers they map from.</summary>
public static class CrmImportFields
{
    public const string FirstName = "first_name";

    public const string LastName = "last_name";

    public const string Email = "email";

    public const string Phone = "phone";

    public const string JobTitle = "job_title";

    public const string Country = "country";

    public const string City = "city";

    public const string ExternalRef = "external_ref";

    public const string OrderedAt = "ordered_at";

    public const string TotalAmount = "total_amount";

    public const string LineCount = "line_count";

    public const string IsCancellation = "is_cancellation";

    public const string ContactExternalRef = "contact_external_ref";

    public const string ContactEmail = "contact_email";

    public const string CustomFieldPrefix = "custom_field:";

    private const string CustomFieldsErrorPrefix = "customFields.";

    public static IReadOnlyList<string> ContactFields { get; } =
    [
        FirstName,
        LastName,
        Email,
        Phone,
        JobTitle,
        Country,
        City,
        ExternalRef,
    ];

    public static IReadOnlyList<string> OrderFields { get; } =
    [
        ExternalRef,
        OrderedAt,
        TotalAmount,
        LineCount,
        IsCancellation,
        ContactExternalRef,
        ContactEmail,
    ];

    public static bool IsContactField(string field) => ContactFields.Contains(field);

    public static bool IsOrderField(string field) => OrderFields.Contains(field);

    public static string CustomField(string key) => CustomFieldPrefix + key;

    public static bool TryGetCustomFieldKey(string field, out string key)
    {
        if (field.StartsWith(CustomFieldPrefix, StringComparison.Ordinal))
        {
            key = field[CustomFieldPrefix.Length..];
            return key.Length > 0;
        }

        key = string.Empty;
        return false;
    }

    /// <summary>The custom field error path the shared value validator uses, for example <c>customFields.score</c>.</summary>
    public static string CustomFieldErrorPath(string key) => CustomFieldsErrorPrefix + key;

    /// <summary>Converts a custom field error path back to the import target field key.</summary>
    public static string FromCustomFieldErrorPath(string field) =>
        field.StartsWith(CustomFieldsErrorPrefix, StringComparison.Ordinal)
            ? CustomField(field[CustomFieldsErrorPrefix.Length..])
            : field;
}
