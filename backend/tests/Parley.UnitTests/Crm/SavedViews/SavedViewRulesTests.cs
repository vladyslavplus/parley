using AwesomeAssertions;
using Parley.Crm.Domain.SavedViews;
using Parley.Crm.Features.SavedViews.Shared;
using Parley.Crm.Shared;
using Parley.Identity.Contracts.Authorization;
using Xunit;

namespace Parley.UnitTests.Crm.SavedViews;

public sealed class SavedViewRulesTests
{
    [Fact]
    public void TryNormalizeState_TrimsDropsEmptyFiltersAndDeduplicatesHiddenColumns()
    {
        var state = new SavedTableViewState
        {
            Filters = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["tagId"] = "   ",
                ["q"] = "  vip  ",
                ["ownerUserId"] = " user-1 ",
            },
            Sort = " name ",
            Order = " asc ",
            PageSize = 50,
            Density = SavedViewDensities.Compact,
            HiddenColumns = ["email", "phone", "email"],
        };

        var valid = SavedViewRules.TryNormalizeState(state, SavedViewTableKeys.Contacts, out var normalized, out var invalidField);

        valid.Should().BeTrue();
        invalidField.Should().BeNull();
        normalized.Filters.Should().ContainKey("q");
        normalized.Filters["q"].Should().Be("vip");
        normalized.Filters.Should().ContainKey("ownerUserId");
        normalized.Filters["ownerUserId"].Should().Be("user-1");
        normalized.Filters.Should().NotContainKey("tagId");
        normalized.Sort.Should().Be("name");
        normalized.Order.Should().Be("asc");
        normalized.PageSize.Should().Be(50);
        normalized.Density.Should().Be(SavedViewDensities.Compact);
        normalized.HiddenColumns.Should().Equal("email", "phone");
    }

    [Theory]
    [InlineData(SavedViewTableKeys.Contacts, "segment")]
    [InlineData(SavedViewTableKeys.Contacts, "clvSegment")]
    [InlineData(SavedViewTableKeys.Companies, "ownerUserId")]
    [InlineData(SavedViewTableKeys.Deals, "companyId")]
    [InlineData(SavedViewTableKeys.Tasks, "tab")]
    [InlineData(SavedViewTableKeys.Orders, "orderedFrom")]
    public void TryNormalizeState_AcceptsAllowedFilterKeys(string tableKey, string filterKey)
    {
        var state = new SavedTableViewState
        {
            Filters = new Dictionary<string, string>(StringComparer.Ordinal) { [filterKey] = "value" },
        };

        SavedViewRules.TryNormalizeState(state, tableKey, out _, out _).Should().BeTrue();
    }

    [Theory]
    [InlineData(SavedViewTableKeys.Contacts, "status")]
    [InlineData(SavedViewTableKeys.Companies, "tagId")]
    [InlineData(SavedViewTableKeys.Deals, "tab")]
    [InlineData(SavedViewTableKeys.Tasks, "orderedFrom")]
    [InlineData(SavedViewTableKeys.Orders, "clvSegment")]
    public void TryNormalizeState_RejectsFilterKeysOutsideTheTableAllowList(string tableKey, string filterKey)
    {
        var state = new SavedTableViewState
        {
            Filters = new Dictionary<string, string>(StringComparer.Ordinal) { [filterKey] = "value" },
        };

        var valid = SavedViewRules.TryNormalizeState(state, tableKey, out _, out var invalidField);

        valid.Should().BeFalse();
        invalidField.Should().Be(nameof(SavedTableViewState.Filters));
    }

    [Fact]
    public void TryNormalizeState_RejectsUnknownTable()
    {
        SavedViewRules.TryNormalizeState(new SavedTableViewState(), "unknown", out _, out _).Should().BeFalse();
    }

    [Fact]
    public void TryNormalizeState_RejectsNullState()
    {
        SavedViewRules.TryNormalizeState(null, SavedViewTableKeys.Contacts, out _, out _).Should().BeFalse();
    }

    [Theory]
    [InlineData(SavedViewTableKeys.Contacts, "amount")]
    [InlineData(SavedViewTableKeys.Companies, "position")]
    [InlineData(SavedViewTableKeys.Deals, "due")]
    [InlineData(SavedViewTableKeys.Tasks, "amount")]
    [InlineData(SavedViewTableKeys.Orders, "title")]
    public void TryNormalizeState_RejectsSortFieldsOutsideTheTableAllowList(string tableKey, string sort)
    {
        var state = new SavedTableViewState { Sort = sort };

        var valid = SavedViewRules.TryNormalizeState(state, tableKey, out _, out var invalidField);

        valid.Should().BeFalse();
        invalidField.Should().Be(nameof(SavedTableViewState.Sort));
    }

    [Fact]
    public void TryNormalizeState_RejectsInvalidOrderPageSizeDensityAndFilterValue()
    {
        SavedViewRules.TryNormalizeState(new SavedTableViewState { Order = "up" }, SavedViewTableKeys.Contacts, out _, out var orderField)
            .Should().BeFalse();
        orderField.Should().Be(nameof(SavedTableViewState.Order));

        SavedViewRules.TryNormalizeState(new SavedTableViewState { PageSize = 25 }, SavedViewTableKeys.Contacts, out _, out var pageSizeField)
            .Should().BeFalse();
        pageSizeField.Should().Be(nameof(SavedTableViewState.PageSize));

        SavedViewRules.TryNormalizeState(new SavedTableViewState { Density = "spacious" }, SavedViewTableKeys.Contacts, out _, out var densityField)
            .Should().BeFalse();
        densityField.Should().Be(nameof(SavedTableViewState.Density));

        var longValue = new string('x', CrmLimits.SavedViewFilterValueMaximumLength + 1);
        SavedViewRules.TryNormalizeState(
                new SavedTableViewState { Filters = new Dictionary<string, string>(StringComparer.Ordinal) { ["q"] = longValue } },
                SavedViewTableKeys.Contacts,
                out _,
                out var filterField)
            .Should().BeFalse();
        filterField.Should().Be(nameof(SavedTableViewState.Filters));
    }

    [Theory]
    [InlineData("bad-key")]
    [InlineData("with space")]
    [InlineData("")]
    public void TryNormalizeState_RejectsInvalidHiddenColumnKeys(string column)
    {
        var state = new SavedTableViewState { HiddenColumns = [column] };

        var valid = SavedViewRules.TryNormalizeState(state, SavedViewTableKeys.Contacts, out _, out var invalidField);

        valid.Should().BeFalse();
        invalidField.Should().Be(nameof(SavedTableViewState.HiddenColumns));
    }

    [Fact]
    public void TryNormalizeState_RejectsTooManyHiddenColumnsAndTooLongColumnKey()
    {
        var tooMany = Enumerable.Range(0, CrmLimits.SavedViewHiddenColumnsMaximum + 1)
            .Select(index => "column_" + index)
            .ToList();
        SavedViewRules.TryNormalizeState(
                new SavedTableViewState { HiddenColumns = tooMany },
                SavedViewTableKeys.Contacts,
                out _,
                out _)
            .Should().BeFalse();

        var tooLong = new string('a', CrmLimits.SavedViewColumnKeyMaximumLength + 1);
        SavedViewRules.TryNormalizeState(
                new SavedTableViewState { HiddenColumns = [tooLong] },
                SavedViewTableKeys.Contacts,
                out _,
                out _)
            .Should().BeFalse();
    }

    [Theory]
    [InlineData(SavedViewTableKeys.Contacts, Permissions.ContactsRead)]
    [InlineData(SavedViewTableKeys.Companies, Permissions.CompaniesRead)]
    [InlineData(SavedViewTableKeys.Deals, Permissions.DealsRead)]
    [InlineData(SavedViewTableKeys.Tasks, Permissions.TasksRead)]
    [InlineData(SavedViewTableKeys.Orders, Permissions.OrdersRead)]
    public void RequiredPermission_MapsEveryTableKey(string tableKey, string expectedPermission)
    {
        SavedViewRules.RequiredPermission(tableKey).Should().Be(expectedPermission);
        SavedViewTableKeys.IsKnown(SavedViewRules.NormalizeTableKey($" {tableKey.ToUpperInvariant()} ")).Should().BeTrue();
    }

    [Fact]
    public void RequiredPermission_RejectsUnknownTable()
    {
        SavedViewRules.RequiredPermission("unknown").Should().BeNull();
        SavedViewTableKeys.IsKnown(null).Should().BeFalse();
        SavedViewDensities.IsKnown("spacious").Should().BeFalse();
    }

    [Fact]
    public void IsValidName_ChecksBlankAndTrimmedLength()
    {
        SavedViewRules.IsValidName(null).Should().BeFalse();
        SavedViewRules.IsValidName("   ").Should().BeFalse();
        SavedViewRules.IsValidName(new string('x', CrmLimits.SavedViewNameMaximumLength + 1)).Should().BeFalse();
        SavedViewRules.IsValidName(new string('x', CrmLimits.SavedViewNameMaximumLength)).Should().BeTrue();
        SavedViewRules.IsValidName("  My view  ").Should().BeTrue();
    }
}
