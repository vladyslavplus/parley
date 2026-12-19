using System.Collections.Frozen;
using Parley.Crm.Domain.SavedViews;
using Parley.Crm.Persistence;
using Parley.Crm.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Paging;
using Parley.SharedKernel.Persistence.Concurrency;

namespace Parley.Crm.Features.SavedViews.Shared;

/// <summary>
/// Table-specific rules of saved table views: the read permission each table needs, the filter keys and sort fields
/// it accepts, and state normalization with validation.
/// </summary>
public static class SavedViewRules
{
    private const int SmallPageSize = 20;
    private const int MediumPageSize = 50;
    private const int LargePageSize = 100;

    private static readonly FrozenSet<int> PageSizes =
        FrozenSet.ToFrozenSet([SmallPageSize, MediumPageSize, LargePageSize]);

    private static readonly FrozenDictionary<string, TableRules> Tables = new Dictionary<string, TableRules>(StringComparer.Ordinal)
    {
        [SavedViewTableKeys.Contacts] = new(
            Permissions.ContactsRead,
            Set(["q", "tagId", "ownerUserId", "segment", "clvSegment"]),
            Set(["name", "created"])),
        [SavedViewTableKeys.Companies] = new(
            Permissions.CompaniesRead,
            Set(["q", "ownerUserId"]),
            Set(["name", "created"])),
        [SavedViewTableKeys.Deals] = new(
            Permissions.DealsRead,
            Set(["q", "ownerUserId", "companyId", "status"]),
            Set(["name", "amount", "created", "position"])),
        [SavedViewTableKeys.Tasks] = new(
            Permissions.TasksRead,
            Set(["q", "tab", "status", "assigneeUserId", "type"]),
            Set(["due", "title", "created"])),
        [SavedViewTableKeys.Orders] = new(
            Permissions.OrdersRead,
            Set(["q", "orderedFrom", "orderedTo", "source", "cancellations"]),
            Set(["ordered", "amount"])),
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Trims and lowercases a table key for lookup.</summary>
    public static string? NormalizeTableKey(string? tableKey) => tableKey?.Trim().ToLowerInvariant();

    /// <summary>True when a trimmed name is non-empty and fits the column.</summary>
    public static bool IsValidName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Trim().Length <= CrmLimits.SavedViewNameMaximumLength;

    /// <summary>The read permission a table requires, or null for an unknown table key.</summary>
    public static string? RequiredPermission(string? tableKey) =>
        tableKey is not null && Tables.TryGetValue(tableKey, out var rules) ? rules.Permission : null;

    /// <summary>
    /// Validates and normalizes a saved view state for the table: trims filter values, drops empty filters, validates
    /// filter keys, sort, order, page size, density and hidden column keys, and deduplicates hidden columns.
    /// </summary>
    public static bool TryNormalizeState(
        SavedTableViewState? state,
        string tableKey,
        out SavedTableViewState normalized,
        out string? invalidField)
    {
        normalized = new SavedTableViewState();
        invalidField = null;
        if (state is null || !Tables.TryGetValue(tableKey, out var rules))
        {
            return false;
        }

        var filters = new Dictionary<string, string>(StringComparer.Ordinal);
        if (state.Filters is not null)
        {
            foreach (var pair in state.Filters.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                if (!rules.FilterKeys.Contains(pair.Key))
                {
                    invalidField = nameof(SavedTableViewState.Filters);
                    return false;
                }

                var value = pair.Value?.Trim();
                if (string.IsNullOrEmpty(value))
                {
                    continue;
                }

                if (value.Length > CrmLimits.SavedViewFilterValueMaximumLength)
                {
                    invalidField = nameof(SavedTableViewState.Filters);
                    return false;
                }

                filters[pair.Key] = value;
            }
        }

        var sort = NormalizeOptional(state.Sort);
        if (sort is not null && !rules.SortFields.Contains(sort))
        {
            invalidField = nameof(SavedTableViewState.Sort);
            return false;
        }

        var order = NormalizeOptional(state.Order);
        if (order is not null && !SortDirections.IsValid(order))
        {
            invalidField = nameof(SavedTableViewState.Order);
            return false;
        }

        if (state.PageSize is { } pageSize && !PageSizes.Contains(pageSize))
        {
            invalidField = nameof(SavedTableViewState.PageSize);
            return false;
        }

        var density = NormalizeOptional(state.Density);
        if (density is not null && !SavedViewDensities.IsKnown(density))
        {
            invalidField = nameof(SavedTableViewState.Density);
            return false;
        }

        var hiddenColumns = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (state.HiddenColumns is not null)
        {
            foreach (var column in state.HiddenColumns)
            {
                if (!IsValidColumnKey(column))
                {
                    invalidField = nameof(SavedTableViewState.HiddenColumns);
                    return false;
                }

                if (seen.Add(column))
                {
                    hiddenColumns.Add(column);
                }
            }
        }

        if (hiddenColumns.Count > CrmLimits.SavedViewHiddenColumnsMaximum)
        {
            invalidField = nameof(SavedTableViewState.HiddenColumns);
            return false;
        }

        normalized = new SavedTableViewState
        {
            Filters = filters,
            Sort = sort,
            Order = order,
            PageSize = state.PageSize,
            Density = density,
            HiddenColumns = hiddenColumns,
        };
        return true;
    }

    /// <summary>True when a database exception is the unique name violation of either saved view scope.</summary>
    public static bool IsNameViolation(Exception exception) =>
        UniqueConstraintViolations.IsViolationOf(exception, CrmSchemaNames.SavedTableViewPrivateNameIndex)
        || UniqueConstraintViolations.IsViolationOf(exception, CrmSchemaNames.SavedTableViewSharedNameIndex);

    private static string? NormalizeOptional(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static bool IsValidColumnKey(string? key) =>
        !string.IsNullOrEmpty(key)
        && key.Length <= CrmLimits.SavedViewColumnKeyMaximumLength
        && key.All(character => char.IsAsciiLetterOrDigit(character) || character == '_');

    private static FrozenSet<string> Set(string[] values) => FrozenSet.ToFrozenSet(values, StringComparer.Ordinal);

    private sealed record TableRules(
        string Permission,
        IReadOnlySet<string> FilterKeys,
        IReadOnlySet<string> SortFields);
}
