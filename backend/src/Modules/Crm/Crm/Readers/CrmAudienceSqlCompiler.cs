using System.Globalization;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Parley.Crm.Contracts.Audience;
using Parley.Crm.Domain.CustomFields;
using Parley.Crm.Persistence;
using Parley.Crm.Shared.CustomFields;
using Parley.SharedKernel.Search;

namespace Parley.Crm.Readers;

/// <summary>
/// Compiles a <see cref="CrmAudienceFilter"/> tree into one parameterized PostgreSQL predicate over the contacts table.
/// Every dynamic value, including custom field keys, JSON payloads, JSON paths and LIKE patterns, travels as a typed
/// <see cref="NpgsqlParameter"/>; no user value is ever interpolated into the SQL text. Unknown custom fields,
/// unsupported operators and values that fail parsing compile fail-closed as <c>FALSE</c>.
/// </summary>
public static class CrmAudienceSqlCompiler
{
    private const string OrganizationParameter = "org";

    private const string ParameterPrefix = "@";

    private const string OrganizationPredicate = "c.\"organization_id\" = @" + OrganizationParameter;

    private const string BasePredicate =
        OrganizationPredicate + " AND c.\"deleted_at\" IS NULL AND c.\"email_normalized\" IS NOT NULL";

    private const string FalsePredicate = "FALSE";

    private const string DateFormatGuard = @"'^\d{4}-\d{2}-\d{2}$'";

    private const string EscapeClause = "ESCAPE '\\'";

    private const string ContactsAlias = "c";

    private const string JsonColumn = ContactsAlias + ".\"custom_fields\"";

    private static readonly string ContactTags = "\"" + CrmSchemaNames.Schema + "\".\"" + CrmSchemaNames.ContactTagsTable + "\"";

    private static readonly string Deals = "\"" + CrmSchemaNames.Schema + "\".\"" + CrmSchemaNames.DealsTable + "\"";

    /// <summary>Compiles the filter and returns the full contact predicate and its typed parameters in placeholder order.</summary>
    public static (string WhereClause, IReadOnlyList<NpgsqlParameter> Parameters) Compile(
        Guid organizationId,
        CrmAudienceFilter filter,
        IReadOnlyDictionary<string, CrmCustomFieldMetadata> customFields)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(customFields);

        var parameters = new List<NpgsqlParameter>
        {
            new(OrganizationParameter, NpgsqlDbType.Uuid) { Value = organizationId },
        };
        var tree = CompileNode(filter, customFields, parameters);
        var whereClause = tree is null ? BasePredicate : $"{BasePredicate} AND ({tree})";
        return (whereClause, parameters);
    }

    private static string? CompileNode(
        CrmAudienceFilter filter,
        IReadOnlyDictionary<string, CrmCustomFieldMetadata> customFields,
        List<NpgsqlParameter> parameters)
    {
        var fragments = new List<string>();
        if (filter.OwnerUserIds.Count > 0)
        {
            var parameter = AddParameter(parameters, filter.OwnerUserIds.ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Uuid);
            fragments.Add($"{ContactsAlias}.\"owner_user_id\" = ANY({parameter})");
        }

        if (filter.CountryCodes.Count > 0)
        {
            var parameter = AddParameter(parameters, filter.CountryCodes.ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Text);
            fragments.Add($"{ContactsAlias}.\"country\" = ANY({parameter})");
        }

        if (filter.TagIds.Count > 0)
        {
            var tags = filter.TagIds.Distinct().ToArray();
            var tagParameter = AddParameter(parameters, tags, NpgsqlDbType.Array | NpgsqlDbType.Uuid);
            var countParameter = AddParameter(parameters, tags.Length, NpgsqlDbType.Integer);
            fragments.Add(
                $"(SELECT COUNT(DISTINCT ct.\"tag_id\") FROM {ContactTags} ct"
                + $" WHERE ct.\"organization_id\" = @{OrganizationParameter}"
                + $" AND ct.\"contact_id\" = {ContactsAlias}.\"id\""
                + $" AND ct.\"tag_id\" = ANY({tagParameter})) = {countParameter}");
        }

        if (filter.LastOrderAtMinUtc is { } lastOrderMinUtc)
        {
            var parameter = AddParameter(parameters, ToUtc(lastOrderMinUtc), NpgsqlDbType.TimestampTz);
            fragments.Add($"({ContactsAlias}.\"last_order_at\" IS NOT NULL AND {ContactsAlias}.\"last_order_at\" >= {parameter})");
        }

        if (filter.DealStageIds.Count > 0)
        {
            var parameter = AddParameter(parameters, filter.DealStageIds.Distinct().ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Uuid);
            fragments.Add(
                $"EXISTS (SELECT 1 FROM {Deals} d WHERE d.\"organization_id\" = @{OrganizationParameter}"
                + $" AND d.\"contact_id\" = {ContactsAlias}.\"id\""
                + $" AND d.\"deleted_at\" IS NULL"
                + $" AND d.\"stage_id\" = ANY({parameter}))");
        }

        foreach (var set in filter.IncludedContactIdSets)
        {
            if (set is null || set.Count == 0)
            {
                fragments.Add(FalsePredicate);
                continue;
            }

            var parameter = AddParameter(parameters, set.Distinct().ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Uuid);
            fragments.Add($"{ContactsAlias}.\"id\" = ANY({parameter})");
        }

        foreach (var customField in filter.CustomFields)
        {
            fragments.Add(customField is null
                ? FalsePredicate
                : CompileCustomField(customField, customFields, parameters));
        }

        foreach (var group in filter.Groups)
        {
            if (group is null)
            {
                fragments.Add(FalsePredicate);
                continue;
            }

            var child = CompileNode(group, customFields, parameters);
            if (child is not null)
            {
                fragments.Add($"({child})");
            }
        }

        if (fragments.Count == 0)
        {
            return null;
        }

        if (string.Equals(filter.Match, CrmAudienceMatchModes.All, StringComparison.Ordinal))
        {
            return string.Join(" AND ", fragments);
        }

        if (string.Equals(filter.Match, CrmAudienceMatchModes.Any, StringComparison.Ordinal))
        {
            return string.Join(" OR ", fragments);
        }

        return FalsePredicate;
    }

    private static string CompileCustomField(
        CrmCustomFieldFilter filter,
        IReadOnlyDictionary<string, CrmCustomFieldMetadata> customFields,
        List<NpgsqlParameter> parameters)
    {
        if (filter.Key is null || !customFields.TryGetValue(filter.Key, out var metadata))
        {
            return FalsePredicate;
        }

        var key = filter.Key;
        var fieldType = metadata.FieldType;
        var operation = filter.Operator;
        var value = filter.Value;

        if (string.Equals(operation, CrmCustomFieldOperators.IsSet, StringComparison.Ordinal))
        {
            var keyParameter = AddParameter(parameters, key, NpgsqlDbType.Text);
            return $"({JsonColumn} ? {keyParameter} AND jsonb_typeof({JsonColumn} -> {keyParameter}) <> 'null')";
        }

        if (string.Equals(operation, CrmCustomFieldOperators.IsNotSet, StringComparison.Ordinal))
        {
            var keyParameter = AddParameter(parameters, key, NpgsqlDbType.Text);
            return $"(NOT ({JsonColumn} ? {keyParameter}) OR jsonb_typeof({JsonColumn} -> {keyParameter}) = 'null')";
        }

        if (string.Equals(operation, CrmCustomFieldOperators.Eq, StringComparison.Ordinal)
            || string.Equals(operation, CrmCustomFieldOperators.Neq, StringComparison.Ordinal))
        {
            if (!TrySerializeContainment(metadata, key, value, out var json))
            {
                return FalsePredicate;
            }

            var jsonParameter = AddParameter(parameters, json, NpgsqlDbType.Jsonb);
            var contains = $"{JsonColumn} @> {jsonParameter}";
            return string.Equals(operation, CrmCustomFieldOperators.Eq, StringComparison.Ordinal)
                ? contains
                : $"NOT ({contains})";
        }

        if (string.Equals(operation, CrmCustomFieldOperators.Contains, StringComparison.Ordinal))
        {
            if (!string.Equals(fieldType, CustomFieldTypes.Text, StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(value))
            {
                return FalsePredicate;
            }

            var keyParameter = AddParameter(parameters, key, NpgsqlDbType.Text);
            var patternParameter = AddParameter(parameters, LikePattern.Contains(value), NpgsqlDbType.Text);
            return $"(jsonb_typeof({JsonColumn} -> {keyParameter}) = 'string'"
                + $" AND ({JsonColumn} ->> {keyParameter}) ILIKE {patternParameter} {EscapeClause})";
        }

        var comparison = operation switch
        {
            CrmCustomFieldOperators.Gt => ">",
            CrmCustomFieldOperators.Gte => ">=",
            CrmCustomFieldOperators.Lt => "<",
            CrmCustomFieldOperators.Lte => "<=",
            _ => null,
        };
        if (comparison is null)
        {
            return FalsePredicate;
        }

        if (string.Equals(fieldType, CustomFieldTypes.Number, StringComparison.Ordinal))
        {
            if (!TryParseNumber(value, out var number))
            {
                return FalsePredicate;
            }

            var keyParameter = AddParameter(parameters, key, NpgsqlDbType.Text);
            var numberParameter = AddParameter(parameters, number, NpgsqlDbType.Numeric);
            return $"(CASE WHEN jsonb_typeof({JsonColumn} -> {keyParameter}) = 'number'"
                + $" THEN ({JsonColumn} ->> {keyParameter})::numeric {comparison} {numberParameter}"
                + " ELSE FALSE END)";
        }

        if (string.Equals(fieldType, CustomFieldTypes.Date, StringComparison.Ordinal))
        {
            if (!TryParseDate(value, out var date))
            {
                return FalsePredicate;
            }

            var keyParameter = AddParameter(parameters, key, NpgsqlDbType.Text);
            var dateParameter = AddParameter(parameters, date, NpgsqlDbType.Date);
            return $"(CASE WHEN jsonb_typeof({JsonColumn} -> {keyParameter}) = 'string'"
                + $" AND ({JsonColumn} ->> {keyParameter}) ~ {DateFormatGuard}"
                + $" THEN ({JsonColumn} ->> {keyParameter})::date {comparison} {dateParameter}"
                + " ELSE FALSE END)";
        }

        return FalsePredicate;
    }

    private static bool TrySerializeContainment(
        CrmCustomFieldMetadata metadata,
        string key,
        string? value,
        out string json)
    {
        json = string.Empty;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        object typed;
        switch (metadata.FieldType)
        {
            case CustomFieldTypes.Text:
                typed = value;
                break;
            case CustomFieldTypes.Select:
                if (!metadata.Options.Contains(value, StringComparer.Ordinal))
                {
                    return false;
                }

                typed = value;
                break;
            case CustomFieldTypes.Number:
                if (!TryParseNumber(value, out var number))
                {
                    return false;
                }

                typed = number;
                break;
            case CustomFieldTypes.Date:
                if (!TryParseDate(value, out var date))
                {
                    return false;
                }

                typed = date.ToString(CustomFieldRules.DateFormat, CultureInfo.InvariantCulture);
                break;
            case CustomFieldTypes.Boolean:
                if (!bool.TryParse(value, out var flag))
                {
                    return false;
                }

                typed = flag;
                break;
            default:
                return false;
        }

        json = JsonSerializer.Serialize(new Dictionary<string, object> { [key] = typed });
        return true;
    }

    private static bool TryParseNumber(string? value, out decimal number) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out number);

    private static bool TryParseDate(string? value, out DateOnly date) =>
        DateOnly.TryParseExact(value, CustomFieldRules.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private static string AddParameter(List<NpgsqlParameter> parameters, object value, NpgsqlDbType type)
    {
        var name = "p" + parameters.Count.ToString(CultureInfo.InvariantCulture);
        parameters.Add(new NpgsqlParameter(name, type) { Value = value });
        return ParameterPrefix + name;
    }

    private static DateTime ToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };
}
