using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Domain.CustomFields;
using Parley.Crm.Domain.Imports;
using Parley.Crm.Features.Imports.Shared;
using Parley.Crm.Options;
using Parley.Crm.Persistence;
using Parley.Crm.Shared;
using Parley.Crm.Shared.CustomFields;
using Parley.SharedKernel.Errors;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Imports;

/// <summary>
/// Parses and validates an import request into a <see cref="CrmImportPlan"/>: delimiter, duplicate
/// mode, CSV syntax, bounds, column mapping and required mappings. Preview and start share it.
/// </summary>
public sealed class CrmImportPlanBuilder(CrmDbContext dbContext, IOptions<CrmImportOptions> options)
{
    public async Task<Result<CrmImportPlan>> BuildAsync(
        string kind,
        string? csvText,
        string? delimiter,
        IReadOnlyDictionary<string, string>? columnMapping,
        string? duplicateMode,
        CancellationToken cancellationToken)
    {
        var normalizedDelimiter = string.IsNullOrEmpty(delimiter) ? CrmImportDelimiters.Comma : delimiter;
        var normalizedDuplicateMode = string.IsNullOrWhiteSpace(duplicateMode) ? CrmImportDuplicateModes.Skip : duplicateMode.Trim();

        var requestErrors = new List<FieldError>();
        if (!CrmImportDelimiters.IsValid(normalizedDelimiter))
        {
            requestErrors.Add(new FieldError(CrmImportRequestFields.Delimiter, CrmErrorCodes.ImportDelimiterInvalid));
        }

        if (!CrmImportDuplicateModes.All.Contains(normalizedDuplicateMode))
        {
            requestErrors.Add(new FieldError(CrmImportRequestFields.DuplicateMode, CrmErrorCodes.ImportDuplicateModeInvalid));
        }
        else if (string.Equals(kind, CrmImportKinds.Orders, StringComparison.Ordinal)
            && string.Equals(normalizedDuplicateMode, CrmImportDuplicateModes.Update, StringComparison.Ordinal))
        {
            requestErrors.Add(new FieldError(CrmImportRequestFields.DuplicateMode, CrmErrorCodes.ImportDuplicateModeInvalid));
        }

        if (requestErrors.Count > 0)
        {
            return Result<CrmImportPlan>.Failure(Error.ValidationWithFields(ErrorCodes.ValidationFailed, requestErrors));
        }

        var parsed = CsvTableParser.Parse(csvText, normalizedDelimiter, options.Value.MaxCsvBytes, options.Value.MaxRows);
        if (!parsed.IsSuccess)
        {
            return Result<CrmImportPlan>.Failure(CrmErrors.Field(CrmImportRequestFields.CsvText, parsed.Error!.Code));
        }

        var table = parsed.Value!;
        IReadOnlyList<CustomFieldDefinition> definitions = string.Equals(kind, CrmImportKinds.Contacts, StringComparison.Ordinal)
            ? await ActiveCustomFieldDefinitions.ReadAsync(dbContext, CustomFieldEntityTypes.Contact, cancellationToken)
            : [];
        var definitionsByKey = definitions.ToDictionary(definition => definition.Key, StringComparer.Ordinal);
        var headerIndexes = new Dictionary<string, int>(table.Headers.Count, StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < table.Headers.Count; index++)
        {
            headerIndexes[table.Headers[index]] = index;
        }

        var mappingErrors = new List<FieldError>();
        var normalizedMapping = new Dictionary<string, string>(StringComparer.Ordinal);
        var mappedFields = new List<string>();
        if (columnMapping is not null)
        {
            foreach (var (rawTarget, rawHeader) in columnMapping)
            {
                var target = rawTarget?.Trim() ?? string.Empty;
                var header = rawHeader?.Trim() ?? string.Empty;
                if (target.Length == 0 || header.Length == 0)
                {
                    continue;
                }

                if (normalizedMapping.ContainsKey(target))
                {
                    mappingErrors.Add(new FieldError(CrmImportRequestFields.ColumnMapping, CrmErrorCodes.ImportMappingInvalid));
                    continue;
                }

                if (!IsKnownField(kind, target, definitionsByKey))
                {
                    var unknownCustom = CrmImportFields.TryGetCustomFieldKey(target, out _);
                    mappingErrors.Add(new FieldError(
                        CrmImportRequestFields.ColumnMapping,
                        unknownCustom ? CrmErrorCodes.CustomFieldUnknownKey : CrmErrorCodes.ImportMappingInvalid));
                    continue;
                }

                if (!headerIndexes.TryGetValue(header, out var headerIndex))
                {
                    mappingErrors.Add(new FieldError(CrmImportRequestFields.ColumnMapping, CrmErrorCodes.ImportMappingInvalid));
                    continue;
                }

                normalizedMapping[target] = table.Headers[headerIndex];
                mappedFields.Add(target);
            }
        }

        AddRequiredMappingError(kind, normalizedMapping, mappingErrors);
        if (mappingErrors.Count > 0)
        {
            return Result<CrmImportPlan>.Failure(Error.ValidationWithFields(ErrorCodes.ValidationFailed, mappingErrors));
        }

        var fieldIndexes = normalizedMapping.ToDictionary(
            pair => pair.Key,
            pair => headerIndexes[pair.Value],
            StringComparer.Ordinal);
        var plan = new CrmImportPlan(
            kind,
            normalizedDelimiter,
            normalizedDuplicateMode,
            table,
            normalizedMapping,
            fieldIndexes,
            mappedFields,
            definitions);
        return Result<CrmImportPlan>.Success(plan);
    }

    private static bool IsKnownField(string kind, string field, IReadOnlyDictionary<string, CustomFieldDefinition> definitions)
    {
        if (string.Equals(kind, CrmImportKinds.Contacts, StringComparison.Ordinal))
        {
            if (CrmImportFields.IsContactField(field))
            {
                return true;
            }

            return CrmImportFields.TryGetCustomFieldKey(field, out var key) && definitions.ContainsKey(key);
        }

        return CrmImportFields.IsOrderField(field);
    }

    private static void AddRequiredMappingError(
        string kind,
        IReadOnlyDictionary<string, string> mapping,
        ICollection<FieldError> errors)
    {
        if (string.Equals(kind, CrmImportKinds.Contacts, StringComparison.Ordinal))
        {
            if (!mapping.ContainsKey(CrmImportFields.FirstName))
            {
                errors.Add(new FieldError(CrmImportRequestFields.ColumnMapping, CrmErrorCodes.ImportMappingInvalid));
            }

            return;
        }

        if (!mapping.ContainsKey(CrmImportFields.ExternalRef)
            || !mapping.ContainsKey(CrmImportFields.OrderedAt)
            || !mapping.ContainsKey(CrmImportFields.TotalAmount))
        {
            errors.Add(new FieldError(CrmImportRequestFields.ColumnMapping, CrmErrorCodes.ImportMappingInvalid));
        }

        if (!mapping.ContainsKey(CrmImportFields.ContactExternalRef) && !mapping.ContainsKey(CrmImportFields.ContactEmail))
        {
            errors.Add(new FieldError(CrmImportRequestFields.ColumnMapping, CrmErrorCodes.ImportMappingInvalid));
        }
    }
}
