using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Parley.Api.Controllers.Crm;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Persistence;
using Parley.Identity.Authorization.Seed;
using Parley.Identity.Contracts.Errors;
using Parley.IntegrationTests.Crm.Support;
using Parley.IntegrationTests.Identity.Support;
using Parley.IntegrationTests.Infrastructure.Auth;
using Parley.IntegrationTests.Infrastructure.Fixtures;
using Parley.IntegrationTests.Infrastructure.Hosting;
using Xunit;

namespace Parley.IntegrationTests.Crm.Contacts;

/// <summary>
/// Bulk contact tagging attaches and detaches tags all-or-nothing, is idempotent, respects the caller's contact scope,
/// needs the write permission and never crosses the organization boundary.
/// </summary>
public sealed class ContactBulkTagsTests(PostgresFixture postgres, MailpitFixture mailpit) : IAsyncLifetime
{
    private const string IdProperty = "id";
    private const short TagColorIndex = 2;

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
    public async Task BulkAttachAndDetach_AreIdempotentAndAllOrNothing()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var firstContact = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactFaker.Create(), token));
        var secondContact = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactFaker.Create(), token));
        var firstTag = await CreateTagAsync(admin, "vip", token);
        var secondTag = await CreateTagAsync(admin, "newsletter", token);
        var contactIds = new[] { firstContact, secondContact };
        var tagIds = new[] { firstTag, secondTag };

        var attach = await admin.PostAsJsonAsync(CrmRoutes.ContactsBulkTags, new { contactIds, tagIds }, token);
        attach.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await CountLinksAsync(owner.OrganizationId, contactIds, tagIds, token)).Should().Be(4);

        var repeatAttach = await admin.PostAsJsonAsync(CrmRoutes.ContactsBulkTags, new { contactIds, tagIds }, token);
        repeatAttach.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await CountLinksAsync(owner.OrganizationId, contactIds, tagIds, token)).Should().Be(4, "attaching existing links adds nothing");

        var detachOneTag = await admin.PostAsJsonAsync(
            CrmRoutes.ContactsBulkTagsRemove,
            new { contactIds, tagIds = new[] { firstTag } },
            token);
        detachOneTag.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await CountLinksAsync(owner.OrganizationId, contactIds, [firstTag], token)).Should().Be(0);
        (await CountLinksAsync(owner.OrganizationId, contactIds, [secondTag], token)).Should().Be(2);

        var repeatDetach = await admin.PostAsJsonAsync(
            CrmRoutes.ContactsBulkTagsRemove,
            new { contactIds, tagIds = new[] { firstTag } },
            token);
        repeatDetach.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await CountLinksAsync(owner.OrganizationId, contactIds, [secondTag], token)).Should().Be(2);

        var missingContact = Guid.CreateVersion7();
        var attachMissingContact = await admin.PostAsJsonAsync(
            CrmRoutes.ContactsBulkTags,
            new { contactIds = new[] { firstContact, missingContact }, tagIds = new[] { firstTag } },
            token);
        attachMissingContact.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CrmApi.ErrorCodeAsync(attachMissingContact, token)).Should().Be(CrmErrorCodes.ContactNotFound);
        (await CountLinksAsync(owner.OrganizationId, [firstContact], [firstTag], token)).Should().Be(0, "one missing contact fails the whole batch");

        var detachMissingContact = await admin.PostAsJsonAsync(
            CrmRoutes.ContactsBulkTagsRemove,
            new { contactIds = new[] { firstContact, missingContact }, tagIds = new[] { secondTag } },
            token);
        detachMissingContact.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CountLinksAsync(owner.OrganizationId, [firstContact], [secondTag], token)).Should().Be(1, "one missing contact removes nothing");

        var attachMissingTag = await admin.PostAsJsonAsync(
            CrmRoutes.ContactsBulkTags,
            new { contactIds = new[] { firstContact }, tagIds = new[] { firstTag, Guid.CreateVersion7() } },
            token);
        attachMissingTag.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CrmApi.ErrorCodeAsync(attachMissingTag, token)).Should().Be(CrmErrorCodes.TagNotFound);
        (await CountLinksAsync(owner.OrganizationId, [firstContact], [firstTag], token)).Should().Be(0, "one missing tag fails the whole batch");

        var detachMissingTag = await admin.PostAsJsonAsync(
            CrmRoutes.ContactsBulkTagsRemove,
            new { contactIds = new[] { firstContact }, tagIds = new[] { secondTag, Guid.CreateVersion7() } },
            token);
        detachMissingTag.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CrmApi.ErrorCodeAsync(detachMissingTag, token)).Should().Be(CrmErrorCodes.TagNotFound);
        (await CountLinksAsync(owner.OrganizationId, [firstContact], [secondTag], token)).Should().Be(1, "one missing tag removes nothing");
    }

    [Fact]
    public async Task BulkTags_WithOutOfScopeContact_FailAndChangeNothing()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var repA = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.SalesRepRoleId, token);
        var repB = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.SalesRepRoleId, token);
        var manager = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.SalesManagerRoleId, token);
        await CrmApi.CreateTeamAsync(_factory, admin, owner.OrganizationId, [repA.UserId, manager.UserId], token);
        var ownedByA = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactFaker.CreateOwnedBy(repA.UserId), token));
        var ownedByB = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactFaker.CreateOwnedBy(repB.UserId), token));
        var tagId = await CreateTagAsync(admin, "vip", token);

        using var managerClient = CrmApi.Client(_factory, manager.AccessToken);
        var response = await managerClient.PostAsJsonAsync(
            CrmRoutes.ContactsBulkTags,
            new { contactIds = new[] { ownedByA, ownedByB }, tagIds = new[] { tagId } },
            token);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CountLinksAsync(owner.OrganizationId, [ownedByA, ownedByB], [tagId], token)).Should().Be(0);
    }

    [Fact]
    public async Task BulkTags_WithViewerRole_ReturnForbidden()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var viewer = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.ViewerRoleId, token);
        var contactId = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactFaker.Create(), token));
        var tagId = await CreateTagAsync(admin, "vip", token);

        using var viewerClient = CrmApi.Client(_factory, viewer.AccessToken);
        var attach = await viewerClient.PostAsJsonAsync(
            CrmRoutes.ContactsBulkTags,
            new { contactIds = new[] { contactId }, tagIds = new[] { tagId } },
            token);
        var detach = await viewerClient.PostAsJsonAsync(
            CrmRoutes.ContactsBulkTagsRemove,
            new { contactIds = new[] { contactId }, tagIds = new[] { tagId } },
            token);

        attach.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CrmApi.ErrorCodeAsync(attach, token)).Should().Be(IdentityErrorCodes.PermissionDenied);
        detach.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CountLinksAsync(owner.OrganizationId, [contactId], [tagId], token)).Should().Be(0);
    }

    [Fact]
    public async Task BulkTags_FromAnotherOrganization_AreNotFound()
    {
        var token = TestContext.Current.CancellationToken;
        var first = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        var second = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var firstClient = CrmApi.Client(_factory, first.AccessToken);
        using var secondClient = CrmApi.Client(_factory, second.AccessToken);
        var firstContact = CrmApi.IdOf(await CrmApi.CreateContactAsync(firstClient, ContactFaker.Create(), token));
        var firstTag = await CreateTagAsync(firstClient, "first", token);
        var secondContact = CrmApi.IdOf(await CrmApi.CreateContactAsync(secondClient, ContactFaker.Create(), token));
        var secondTag = await CreateTagAsync(secondClient, "second", token);

        var foreignContact = await secondClient.PostAsJsonAsync(
            CrmRoutes.ContactsBulkTags,
            new { contactIds = new[] { firstContact }, tagIds = new[] { secondTag } },
            token);
        var foreignTag = await secondClient.PostAsJsonAsync(
            CrmRoutes.ContactsBulkTags,
            new { contactIds = new[] { secondContact }, tagIds = new[] { firstTag } },
            token);

        foreignContact.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CrmApi.ErrorCodeAsync(foreignContact, token)).Should().Be(CrmErrorCodes.ContactNotFound);
        foreignTag.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CrmApi.ErrorCodeAsync(foreignTag, token)).Should().Be(CrmErrorCodes.TagNotFound);
        (await CountLinksAsync(first.OrganizationId, [firstContact], [firstTag], token)).Should().Be(0);
        (await CountLinksAsync(second.OrganizationId, [secondContact], [secondTag], token)).Should().Be(0);
    }

    private static async Task<Guid> CreateTagAsync(HttpClient admin, string name, CancellationToken token)
    {
        var response = await admin.PostAsJsonAsync(CrmRoutes.Tags, new { name, colorIndex = TagColorIndex }, token);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await AuthTestClient.ReadJsonAsync(response, token)).GetProperty(IdProperty).GetGuid();
    }

    private async Task<int> CountLinksAsync(
        Guid organizationId,
        IReadOnlyCollection<Guid> contactIds,
        IReadOnlyCollection<Guid> tagIds,
        CancellationToken token)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
        return await db.ContactTags
            .IgnoreQueryFilters()
            .CountAsync(
                link => link.OrganizationId == organizationId
                    && contactIds.Contains(link.ContactId)
                    && tagIds.Contains(link.TagId),
                token);
    }
}
