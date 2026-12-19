using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Parley.Api.Controllers.Crm;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Domain.SavedViews;
using Parley.Identity.Authorization.Seed;
using Parley.Identity.Contracts.Authorization;
using Parley.Identity.Contracts.Errors;
using Parley.IntegrationTests.Access.Support;
using Parley.IntegrationTests.Crm.Support;
using Parley.IntegrationTests.Identity.Support;
using Parley.IntegrationTests.Infrastructure.Auth;
using Parley.IntegrationTests.Infrastructure.Fixtures;
using Parley.IntegrationTests.Infrastructure.Hosting;
using Parley.SharedKernel.Errors;
using Xunit;

namespace Parley.IntegrationTests.Crm.SavedViews;

/// <summary>
/// Saved table views are private to their user or managed by organization administrators, enforce the table read
/// permission, validate typed table state and unique names, guard stale versions and stay inside one organization.
/// </summary>
public sealed class SavedTableViewsTests(PostgresFixture postgres, MailpitFixture mailpit) : IAsyncLifetime
{
    private const string IdProperty = "id";
    private const string NameProperty = "name";
    private const string VersionProperty = "version";
    private const string StateProperty = "state";
    private const string FiltersProperty = "filters";
    private const string SortProperty = "sort";
    private const string OrderProperty = "order";
    private const string PageSizeProperty = "pageSize";
    private const string DensityProperty = "density";
    private const string HiddenColumnsProperty = "hiddenColumns";
    private const string IsSharedProperty = "isShared";
    private const string IsOwnerProperty = "isOwner";
    private const string DuplicateName = "My view";
    private const string SharedName = "Shared view";
    private const string InvalidTableKey = "bogus";

    private IdentityApiFactory _factory = null!;

    public async ValueTask InitializeAsync()
    {
        await postgres.ResetDataAsync(TestContext.Current.CancellationToken);
        _factory = new IdentityApiFactory(postgres, mailpit);
    }

    public ValueTask DisposeAsync()
    {
        _factory.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task PrivateViews_AreOwnedAndHiddenFromOtherUsers()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var viewer = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.ViewerRoleId, token);
        using var viewerClient = CrmApi.Client(_factory, viewer.AccessToken);

        var created = await viewerClient.PostAsJsonAsync(CrmRoutes.SavedViews, new
        {
            tableKey = SavedViewTableKeys.Contacts,
            name = "My VIP",
            isShared = false,
            state = new
            {
                filters = new Dictionary<string, string> { ["q"] = "  vip  " },
                sort = "name",
                order = "asc",
                pageSize = 50,
                density = SavedViewDensities.Compact,
                hiddenColumns = new[] { "email", "email" },
            },
        }, token);
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var view = await AuthTestClient.ReadJsonAsync(created, token);
        var id = view.GetProperty(IdProperty).GetGuid();
        view.GetProperty(IsOwnerProperty).GetBoolean().Should().BeTrue();
        view.GetProperty(StateProperty).GetProperty(FiltersProperty).GetProperty("q").GetString().Should().Be("vip");
        view.GetProperty(StateProperty).GetProperty(SortProperty).GetString().Should().Be("name");
        view.GetProperty(StateProperty).GetProperty(OrderProperty).GetString().Should().Be("asc");
        view.GetProperty(StateProperty).GetProperty(PageSizeProperty).GetInt32().Should().Be(50);
        view.GetProperty(StateProperty).GetProperty(DensityProperty).GetString().Should().Be(SavedViewDensities.Compact);
        view.GetProperty(StateProperty).GetProperty(HiddenColumnsProperty).GetArrayLength().Should().Be(1);
        var firstVersion = view.GetProperty(VersionProperty).GetUInt32();

        var ownList = await ListAsync(viewerClient, SavedViewTableKeys.Contacts, token);
        ownList.EnumerateArray().Should().Contain(row => row.GetProperty(IdProperty).GetGuid() == id);
        var adminList = await ListAsync(admin, SavedViewTableKeys.Contacts, token);
        adminList.EnumerateArray().Should().NotContain(row => row.GetProperty(IdProperty).GetGuid() == id);

        var foreignUpdate = await admin.PutAsJsonAsync(
            IdentityApi.Route(CrmRoutes.SavedViewById, id),
            new
            {
                name = "Hijacked",
                isShared = false,
                state = new { filters = new Dictionary<string, string>() },
                version = firstVersion,
            },
            token);
        var foreignDelete = await admin.DeleteAsync(IdentityApi.Route(CrmRoutes.SavedViewById, id), token);
        foreignUpdate.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CrmApi.ErrorCodeAsync(foreignUpdate, token)).Should().Be(CrmErrorCodes.SavedViewNotFound);
        foreignDelete.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CrmApi.ErrorCodeAsync(foreignDelete, token)).Should().Be(CrmErrorCodes.SavedViewNotFound);

        var updated = await viewerClient.PutAsJsonAsync(
            IdentityApi.Route(CrmRoutes.SavedViewById, id),
            new
            {
                name = "My VIP 2",
                isShared = false,
                state = new { filters = new Dictionary<string, string> { ["q"] = "v2" } },
                version = firstVersion,
            },
            token);
        updated.StatusCode.Should().Be(HttpStatusCode.OK);
        var updatedView = await AuthTestClient.ReadJsonAsync(updated, token);
        updatedView.GetProperty(NameProperty).GetString().Should().Be("My VIP 2");
        updatedView.GetProperty(StateProperty).GetProperty(FiltersProperty).GetProperty("q").GetString().Should().Be("v2");
        updatedView.GetProperty(VersionProperty).GetUInt32().Should().NotBe(firstVersion);

        var stale = await viewerClient.PutAsJsonAsync(
            IdentityApi.Route(CrmRoutes.SavedViewById, id),
            new
            {
                name = "Stale",
                isShared = false,
                state = new { filters = new Dictionary<string, string>() },
                version = firstVersion,
            },
            token);
        stale.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await CrmApi.ErrorCodeAsync(stale, token)).Should().Be(CrmErrorCodes.SavedViewVersionConflict);

        var deleted = await viewerClient.DeleteAsync(IdentityApi.Route(CrmRoutes.SavedViewById, id), token);
        deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var afterDelete = await ListAsync(viewerClient, SavedViewTableKeys.Contacts, token);
        afterDelete.EnumerateArray().Should().NotContain(row => row.GetProperty(IdProperty).GetGuid() == id);
        var deleteAgain = await viewerClient.DeleteAsync(IdentityApi.Route(CrmRoutes.SavedViewById, id), token);
        deleteAgain.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Create_WithoutTableReadPermission_ReturnsForbidden()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var customClient = await CreateCustomMemberClientAsync(owner.OrganizationId, Permissions.DashboardsView, token);

        var create = await customClient.PostAsJsonAsync(CrmRoutes.SavedViews, new
        {
            tableKey = SavedViewTableKeys.Contacts,
            name = "No access",
            isShared = false,
            state = new { },
        }, token);
        var list = await customClient.GetAsync($"{CrmRoutes.SavedViews}?table={SavedViewTableKeys.Contacts}", token);

        create.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CrmApi.ErrorCodeAsync(create, token)).Should().Be(IdentityErrorCodes.PermissionDenied);
        list.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CrmApi.ErrorCodeAsync(list, token)).Should().Be(IdentityErrorCodes.PermissionDenied);
    }

    [Fact]
    public async Task SharedViews_AreManagedByAdminsAndVisibleToMembers()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var viewer = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.ViewerRoleId, token);
        using var viewerClient = CrmApi.Client(_factory, viewer.AccessToken);

        var created = await admin.PostAsJsonAsync(CrmRoutes.SavedViews, new
        {
            tableKey = SavedViewTableKeys.Deals,
            name = SharedName,
            isShared = true,
            state = new
            {
                filters = new Dictionary<string, string> { ["status"] = "open" },
                sort = "amount",
                order = "desc",
            },
        }, token);
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var shared = await AuthTestClient.ReadJsonAsync(created, token);
        var sharedId = shared.GetProperty(IdProperty).GetGuid();
        var firstVersion = shared.GetProperty(VersionProperty).GetUInt32();

        var viewerList = await ListAsync(viewerClient, SavedViewTableKeys.Deals, token);
        var visible = viewerList.EnumerateArray().Single(row => row.GetProperty(IdProperty).GetGuid() == sharedId);
        visible.GetProperty(IsOwnerProperty).GetBoolean().Should().BeFalse();

        var viewerSharedCreate = await viewerClient.PostAsJsonAsync(CrmRoutes.SavedViews, new
        {
            tableKey = SavedViewTableKeys.Deals,
            name = "Viewer shared",
            isShared = true,
            state = new { },
        }, token);
        viewerSharedCreate.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CrmApi.ErrorCodeAsync(viewerSharedCreate, token)).Should().Be(CrmErrorCodes.SavedViewShareNotPermitted);

        var privateCreate = await viewerClient.PostAsJsonAsync(CrmRoutes.SavedViews, new
        {
            tableKey = SavedViewTableKeys.Deals,
            name = "Viewer private",
            isShared = false,
            state = new { },
        }, token);
        privateCreate.StatusCode.Should().Be(HttpStatusCode.Created);
        var privateView = await AuthTestClient.ReadJsonAsync(privateCreate, token);
        var privateId = privateView.GetProperty(IdProperty).GetGuid();
        var privateVersion = privateView.GetProperty(VersionProperty).GetUInt32();

        var promote = await viewerClient.PutAsJsonAsync(
            IdentityApi.Route(CrmRoutes.SavedViewById, privateId),
            new
            {
                name = "Viewer private",
                isShared = true,
                state = new { },
                version = privateVersion,
            },
            token);
        promote.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CrmApi.ErrorCodeAsync(promote, token)).Should().Be(CrmErrorCodes.SavedViewShareNotPermitted);

        var viewerUpdate = await viewerClient.PutAsJsonAsync(
            IdentityApi.Route(CrmRoutes.SavedViewById, sharedId),
            new
            {
                name = "Changed",
                isShared = true,
                state = new { },
                version = firstVersion,
            },
            token);
        var viewerDelete = await viewerClient.DeleteAsync(IdentityApi.Route(CrmRoutes.SavedViewById, sharedId), token);
        viewerUpdate.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CrmApi.ErrorCodeAsync(viewerUpdate, token)).Should().Be(CrmErrorCodes.SavedViewShareNotPermitted);
        viewerDelete.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CrmApi.ErrorCodeAsync(viewerDelete, token)).Should().Be(CrmErrorCodes.SavedViewShareNotPermitted);

        var adminUpdate = await admin.PutAsJsonAsync(
            IdentityApi.Route(CrmRoutes.SavedViewById, sharedId),
            new
            {
                name = "Shared view updated",
                isShared = true,
                state = new { filters = new Dictionary<string, string> { ["status"] = "won" } },
                version = firstVersion,
            },
            token);
        adminUpdate.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = await AuthTestClient.ReadJsonAsync(adminUpdate, token);
        updated.GetProperty(NameProperty).GetString().Should().Be("Shared view updated");
        updated.GetProperty(VersionProperty).GetUInt32().Should().NotBe(firstVersion);

        var adminDelete = await admin.DeleteAsync(IdentityApi.Route(CrmRoutes.SavedViewById, sharedId), token);
        adminDelete.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var afterDelete = await ListAsync(viewerClient, SavedViewTableKeys.Deals, token);
        afterDelete.EnumerateArray().Should().NotContain(row => row.GetProperty(IdProperty).GetGuid() == sharedId);
    }

    [Fact]
    public async Task UnsharingSharedView_TransfersOwnershipToUnsharingAdmin()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var creator = CrmApi.Client(_factory, owner.AccessToken);
        var secondAdmin = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.AdminRoleId, token);
        using var secondAdminClient = CrmApi.Client(_factory, secondAdmin.AccessToken);

        var created = await creator.PostAsJsonAsync(CrmRoutes.SavedViews, new
        {
            tableKey = SavedViewTableKeys.Contacts,
            name = SharedName,
            isShared = true,
            state = new { },
        }, token);
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var shared = await AuthTestClient.ReadJsonAsync(created, token);
        var id = shared.GetProperty(IdProperty).GetGuid();
        var version = shared.GetProperty(VersionProperty).GetUInt32();

        var unshared = await secondAdminClient.PutAsJsonAsync(
            IdentityApi.Route(CrmRoutes.SavedViewById, id),
            new
            {
                name = SharedName,
                isShared = false,
                state = new { },
                version,
            },
            token);
        unshared.StatusCode.Should().Be(HttpStatusCode.OK);
        var unsharedView = await AuthTestClient.ReadJsonAsync(unshared, token);
        unsharedView.GetProperty(IsSharedProperty).GetBoolean().Should().BeFalse();
        unsharedView.GetProperty(IsOwnerProperty).GetBoolean().Should().BeTrue();

        var secondAdminList = await ListAsync(secondAdminClient, SavedViewTableKeys.Contacts, token);
        secondAdminList.EnumerateArray().Should().Contain(row => row.GetProperty(IdProperty).GetGuid() == id);
        var creatorList = await ListAsync(creator, SavedViewTableKeys.Contacts, token);
        creatorList.EnumerateArray().Should().NotContain(row => row.GetProperty(IdProperty).GetGuid() == id);
    }

    [Fact]
    public async Task DuplicateNames_AreRejectedPerScopeAndNormalized()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var viewer = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.ViewerRoleId, token);
        using var viewerClient = CrmApi.Client(_factory, viewer.AccessToken);

        var first = await viewerClient.PostAsJsonAsync(CrmRoutes.SavedViews, new
        {
            tableKey = SavedViewTableKeys.Contacts,
            name = DuplicateName,
            isShared = false,
            state = new { },
        }, token);
        first.StatusCode.Should().Be(HttpStatusCode.Created);

        var duplicatePrivate = await viewerClient.PostAsJsonAsync(CrmRoutes.SavedViews, new
        {
            tableKey = SavedViewTableKeys.Contacts,
            name = "  my VIEW ",
            isShared = false,
            state = new { },
        }, token);
        duplicatePrivate.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await CrmApi.ErrorCodeAsync(duplicatePrivate, token)).Should().Be(CrmErrorCodes.SavedViewNameTaken);

        var otherTable = await viewerClient.PostAsJsonAsync(CrmRoutes.SavedViews, new
        {
            tableKey = SavedViewTableKeys.Companies,
            name = DuplicateName,
            isShared = false,
            state = new { },
        }, token);
        otherTable.StatusCode.Should().Be(HttpStatusCode.Created);

        var sameNameAnotherUser = await admin.PostAsJsonAsync(CrmRoutes.SavedViews, new
        {
            tableKey = SavedViewTableKeys.Contacts,
            name = DuplicateName,
            isShared = false,
            state = new { },
        }, token);
        sameNameAnotherUser.StatusCode.Should().Be(HttpStatusCode.Created);

        var shared = await admin.PostAsJsonAsync(CrmRoutes.SavedViews, new
        {
            tableKey = SavedViewTableKeys.Tasks,
            name = SharedName,
            isShared = true,
            state = new { },
        }, token);
        shared.StatusCode.Should().Be(HttpStatusCode.Created);

        var duplicateShared = await admin.PostAsJsonAsync(CrmRoutes.SavedViews, new
        {
            tableKey = SavedViewTableKeys.Tasks,
            name = " shared VIEW ",
            isShared = true,
            state = new { },
        }, token);
        duplicateShared.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await CrmApi.ErrorCodeAsync(duplicateShared, token)).Should().Be(CrmErrorCodes.SavedViewNameTaken);

        var privateWithSharedName = await viewerClient.PostAsJsonAsync(CrmRoutes.SavedViews, new
        {
            tableKey = SavedViewTableKeys.Tasks,
            name = SharedName,
            isShared = false,
            state = new { },
        }, token);
        privateWithSharedName.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task InvalidFilterKey_AndUnknownTable_ReturnValidationFailure()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);

        var invalidState = await admin.PostAsJsonAsync(CrmRoutes.SavedViews, new
        {
            tableKey = SavedViewTableKeys.Contacts,
            name = "Bad filter",
            isShared = false,
            state = new
            {
                filters = new Dictionary<string, string> { ["status"] = "open" },
            },
        }, token);
        var invalidTable = await admin.GetAsync($"{CrmRoutes.SavedViews}?table={InvalidTableKey}", token);

        invalidState.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CrmApi.ErrorCodeAsync(invalidState, token)).Should().Be(ErrorCodes.ValidationFailed);
        invalidTable.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CrmApi.ErrorCodeAsync(invalidTable, token)).Should().Be(ErrorCodes.ValidationFailed);
    }

    [Fact]
    public async Task SavedViews_AreIsolatedPerOrganization()
    {
        var token = TestContext.Current.CancellationToken;
        var first = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        var second = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var firstClient = CrmApi.Client(_factory, first.AccessToken);
        using var secondClient = CrmApi.Client(_factory, second.AccessToken);

        var created = await firstClient.PostAsJsonAsync(CrmRoutes.SavedViews, new
        {
            tableKey = SavedViewTableKeys.Orders,
            name = SharedName,
            isShared = true,
            state = new { },
        }, token);
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var view = await AuthTestClient.ReadJsonAsync(created, token);
        var id = view.GetProperty(IdProperty).GetGuid();
        var version = view.GetProperty(VersionProperty).GetUInt32();

        var foreignList = await ListAsync(secondClient, SavedViewTableKeys.Orders, token);
        foreignList.EnumerateArray().Should().NotContain(row => row.GetProperty(IdProperty).GetGuid() == id);
        var foreignUpdate = await secondClient.PutAsJsonAsync(
            IdentityApi.Route(CrmRoutes.SavedViewById, id),
            new { name = "Hijacked", isShared = true, state = new { }, version },
            token);
        var foreignDelete = await secondClient.DeleteAsync(IdentityApi.Route(CrmRoutes.SavedViewById, id), token);
        foreignUpdate.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CrmApi.ErrorCodeAsync(foreignUpdate, token)).Should().Be(CrmErrorCodes.SavedViewNotFound);
        foreignDelete.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var sameNameInSecondOrg = await secondClient.PostAsJsonAsync(CrmRoutes.SavedViews, new
        {
            tableKey = SavedViewTableKeys.Orders,
            name = SharedName,
            isShared = true,
            state = new { },
        }, token);
        sameNameInSecondOrg.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    private static async Task<JsonElement> ListAsync(HttpClient client, string tableKey, CancellationToken token)
    {
        var response = await client.GetAsync($"{CrmRoutes.SavedViews}?table={tableKey}", token);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return await AuthTestClient.ReadJsonAsync(response, token);
    }

    private async Task<HttpClient> CreateCustomMemberClientAsync(Guid organizationId, string permission, CancellationToken token)
    {
        var roleId = await AccessTestData.AddCustomRoleAsync(
            _factory.Services,
            organizationId,
            $"custom-{Guid.CreateVersion7():N}",
            permission,
            token);
        var (_, email) = await IdentitySetup.AddMemberAsync(_factory, organizationId, roleId, token);
        var tokens = await IdentityApi.SignInAsync(_factory, email, token);
        return CrmApi.Client(_factory, tokens.AccessToken);
    }
}
