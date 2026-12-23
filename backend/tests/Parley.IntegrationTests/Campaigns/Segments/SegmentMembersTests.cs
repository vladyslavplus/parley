using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Parley.Api.Controllers.Campaigns;
using Parley.Api.Controllers.Crm;
using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Domain.Campaigns;
using Parley.Campaigns.Features.Campaigns.Prepare;
using Parley.Campaigns.Shared;
using Parley.Identity.Authorization.Seed;
using Parley.Identity.Contracts.Authorization;
using Parley.Identity.Contracts.Errors;
using Parley.IntegrationTests.Access.Support;
using Parley.IntegrationTests.Crm.Support;
using Parley.IntegrationTests.Identity.Support;
using Parley.IntegrationTests.Infrastructure.Auth;
using Parley.IntegrationTests.Infrastructure.Fixtures;
using Parley.IntegrationTests.Infrastructure.Hosting;
using Parley.IntegrationTests.Infrastructure.Paging;
using Xunit;

namespace Parley.IntegrationTests.Campaigns.Segments;

/// <summary>
/// Manual segment membership: add and remove endpoints, limits and authorization, and the same union or static-only
/// semantics in segment preview and campaign audience freeze.
/// </summary>
public sealed class SegmentMembersTests(PostgresFixture postgres, MailpitFixture mailpit) : IAsyncLifetime
{
    private const string IdProperty = "id";
    private const string ChangedCountProperty = "changedCount";
    private const string TotalMemberCountProperty = "totalMemberCount";
    private const string ManualMemberCountProperty = "manualMemberCount";
    private const string CountProperty = "count";
    private const string StatusProperty = "status";
    private const string EmailDomain = "@segments.example.test";
    private const string Locale = "en";
    private const int HoldoutShareBps = 5000;
    private const short TagColorIndex = 1;
    private const string UnpolledQueueKey = "Campaigns:Prepare:QueueName";
    private const string UnpolledQueueName = "campaigns-prepare-unpolled";
    private const string SegmentMembersTable = "segment_members";

    private IdentityApiFactory _factory = null!;

    public async ValueTask InitializeAsync()
    {
        await postgres.ResetDataAsync(TestContext.Current.CancellationToken);
        _factory = new IdentityApiFactory(
            postgres,
            mailpit,
            new Dictionary<string, string?> { [UnpolledQueueKey] = UnpolledQueueName });
    }

    public ValueTask DisposeAsync()
    {
        _factory.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task AddAndRemoveMembers_UpdateCountsIdempotentlyAndExposeManualMemberCount()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var first = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactAt("first"), token));
        var second = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactAt("second"), token));
        var third = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactAt("third"), token));
        var segmentId = await CreateSegmentAsync(admin, new { }, token);

        var created = await GetSegmentAsync(admin, segmentId, token);
        created.GetProperty(ManualMemberCountProperty).GetInt32().Should().Be(0);

        var firstAdd = await AddMembersAsync(admin, segmentId, [first, second], token);
        firstAdd.StatusCode.Should().Be(HttpStatusCode.OK);
        var firstAddView = await AuthTestClient.ReadJsonAsync(firstAdd, token);
        firstAddView.GetProperty(ChangedCountProperty).GetInt32().Should().Be(2);
        firstAddView.GetProperty(TotalMemberCountProperty).GetInt32().Should().Be(2);

        var duplicateAdd = await AddMembersAsync(admin, segmentId, [first, second], token);
        duplicateAdd.StatusCode.Should().Be(HttpStatusCode.OK);
        var duplicateView = await AuthTestClient.ReadJsonAsync(duplicateAdd, token);
        duplicateView.GetProperty(ChangedCountProperty).GetInt32().Should().Be(0);
        duplicateView.GetProperty(TotalMemberCountProperty).GetInt32().Should().Be(2);

        var partialAdd = await AddMembersAsync(admin, segmentId, [second, third], token);
        partialAdd.StatusCode.Should().Be(HttpStatusCode.OK);
        var partialView = await AuthTestClient.ReadJsonAsync(partialAdd, token);
        partialView.GetProperty(ChangedCountProperty).GetInt32().Should().Be(1);
        partialView.GetProperty(TotalMemberCountProperty).GetInt32().Should().Be(3);

        var get = await GetSegmentAsync(admin, segmentId, token);
        get.GetProperty(ManualMemberCountProperty).GetInt32().Should().Be(3);
        var summaries = await ListPages.ReadAllAsync(admin, CampaignsRoutes.Segments, token);
        var summary = summaries.Single(row => row.GetProperty(IdProperty).GetGuid() == segmentId);
        summary.GetProperty(ManualMemberCountProperty).GetInt32().Should().Be(3);

        var firstRemove = await RemoveMembersAsync(admin, segmentId, [first, third], token);
        firstRemove.StatusCode.Should().Be(HttpStatusCode.OK);
        var firstRemoveView = await AuthTestClient.ReadJsonAsync(firstRemove, token);
        firstRemoveView.GetProperty(ChangedCountProperty).GetInt32().Should().Be(2);
        firstRemoveView.GetProperty(TotalMemberCountProperty).GetInt32().Should().Be(1);

        var duplicateRemove = await RemoveMembersAsync(admin, segmentId, [first, third], token);
        duplicateRemove.StatusCode.Should().Be(HttpStatusCode.OK);
        var duplicateRemoveView = await AuthTestClient.ReadJsonAsync(duplicateRemove, token);
        duplicateRemoveView.GetProperty(ChangedCountProperty).GetInt32().Should().Be(0);
        duplicateRemoveView.GetProperty(TotalMemberCountProperty).GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task AddAndRemoveMembers_EnforceSegmentStatePermissionsContactScopeAndLimit()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var contact = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactAt("member"), token));
        var liveSegment = await CreateSegmentAsync(admin, new { }, token);

        var viewer = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.ViewerRoleId, token);
        using var viewerClient = CrmApi.Client(_factory, viewer.AccessToken);
        var forbiddenAdd = await AddMembersAsync(viewerClient, liveSegment, [contact], token);
        var forbiddenRemove = await RemoveMembersAsync(viewerClient, liveSegment, [contact], token);
        forbiddenAdd.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CrmApi.ErrorCodeAsync(forbiddenAdd, token)).Should().Be(IdentityErrorCodes.PermissionDenied);
        forbiddenRemove.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var campaignOnlyClient = await CreateCustomMemberClientAsync(
            owner.OrganizationId,
            Permissions.CampaignsManage,
            token);
        using (campaignOnlyClient)
        {
            var outOfScope = await AddMembersAsync(campaignOnlyClient, liveSegment, [contact], token);
            outOfScope.StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await CrmApi.ErrorCodeAsync(outOfScope, token)).Should().Be(CampaignsErrorCodes.SegmentContactNotFound);
        }

        var otherOwner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var otherClient = CrmApi.Client(_factory, otherOwner.AccessToken);
        var foreignContact = CrmApi.IdOf(await CrmApi.CreateContactAsync(otherClient, ContactAt("foreign"), token));
        var foreign = await AddMembersAsync(admin, liveSegment, [foreignContact], token);
        foreign.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CrmApi.ErrorCodeAsync(foreign, token)).Should().Be(CampaignsErrorCodes.SegmentContactNotFound);

        var archivedSegment = await CreateSegmentAsync(admin, new { }, token);
        var archive = await admin.DeleteAsync(IdentityApi.Route(CampaignsRoutes.SegmentById, archivedSegment), token);
        archive.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var archivedAdd = await AddMembersAsync(admin, archivedSegment, [contact], token);
        var archivedRemove = await RemoveMembersAsync(admin, archivedSegment, [contact], token);
        var archivedPreview = await admin.PostAsJsonAsync(
            $"{CampaignsRoutes.SegmentPreview}?segmentId={archivedSegment:D}",
            new { },
            token);
        archivedAdd.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CrmApi.ErrorCodeAsync(archivedAdd, token)).Should().Be(CampaignsErrorCodes.SegmentNotFound);
        archivedRemove.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CrmApi.ErrorCodeAsync(archivedRemove, token)).Should().Be(CampaignsErrorCodes.SegmentNotFound);
        archivedPreview.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CrmApi.ErrorCodeAsync(archivedPreview, token)).Should().Be(CampaignsErrorCodes.SegmentNotFound);

        await InsertGeneratedMembersAsync(owner.OrganizationId, liveSegment, CampaignsLimits.SegmentMembersMaximumCount, token);
        var atLimit = await AddMembersAsync(admin, liveSegment, [contact], token);
        atLimit.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CrmApi.ErrorCodeAsync(atLimit, token)).Should().Be(CampaignsErrorCodes.SegmentMembersLimitExceeded);
    }

    [Fact]
    public async Task Preview_StaticManualSegment_SelectsOnlyEligibleManualMembers()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var first = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactAt("first"), token));
        var second = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactAt("second"), token));
        await CrmApi.CreateContactAsync(admin, ContactAt("not-manual"), token);
        var noEmail = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactAt("no-email", withEmail: false), token));
        var segmentId = await CreateSegmentAsync(admin, new { }, token);
        var added = await AddMembersAsync(admin, segmentId, [first, second, noEmail], token);
        added.StatusCode.Should().Be(HttpStatusCode.OK);

        var staticPreview = await PreviewAsync(admin, new { }, segmentId, token);
        staticPreview.GetProperty(CountProperty).GetInt32().Should().Be(2, "only email-bearing manual members are eligible");
        staticPreview.GetProperty("sample").EnumerateArray()
            .Select(id => id.GetGuid())
            .Should()
            .BeEquivalentTo(new[] { first, second });

        var unfilteredPreview = await PreviewAsync(admin, new { }, null, token);
        unfilteredPreview.GetProperty(CountProperty).GetInt32().Should().Be(3);

        var campaignId = await CreateCampaignAsync(admin, await CreateTemplateAsync(admin, token), segmentId, token);
        await FreezeAsync(owner.OrganizationId, campaignId, admin, token);
        (await ReadRecipientContactIdsAsync(campaignId, token)).Should().BeEquivalentTo(new[] { first, second });
    }

    [Fact]
    public async Task PreviewAndFreeze_HybridSegment_UseUnionAndExcludeIneligibleContacts()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var tagId = await CreateTagAsync(admin, "vip", token);
        var ruleContact = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactAt("rule"), token));
        var manualBody = ContactAt("manual");
        var manualContact = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, manualBody, token));
        var neither = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactAt("neither"), token));
        var suppressedBody = ContactAt("suppressed");
        var suppressedContact = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, suppressedBody, token));
        var noEmailRule = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactAt("no-email-rule", withEmail: false), token));
        var deletedRule = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactAt("deleted-rule"), token));
        var noEmailManual = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactAt("no-email-manual", withEmail: false), token));
        await AttachTagAsync(admin, ruleContact, tagId, token);
        await AttachTagAsync(admin, noEmailRule, tagId, token);
        await AttachTagAsync(admin, deletedRule, tagId, token);
        (await admin.DeleteAsync(CrmApi.ContactRoute(deletedRule), token)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var segmentId = await CreateSegmentAsync(admin, new { tagIds = new[] { tagId } }, token);
        var added = await AddMembersAsync(admin, segmentId, [manualContact, suppressedContact, noEmailManual], token);
        added.StatusCode.Should().Be(HttpStatusCode.OK);

        var preview = await PreviewAsync(admin, new { tagIds = new[] { tagId } }, segmentId, token);
        preview.GetProperty(CountProperty).GetInt32().Should().Be(3);
        preview.GetProperty("sample").EnumerateArray()
            .Select(id => id.GetGuid())
            .Should()
            .BeEquivalentTo(new[] { ruleContact, manualContact, suppressedContact });

        var suppression = await admin.PostAsJsonAsync(CampaignsRoutes.Suppressions, new { email = suppressedBody.Email }, token);
        suppression.StatusCode.Should().Be(HttpStatusCode.Created);

        var get = await GetSegmentAsync(admin, segmentId, token);
        get.GetProperty(ManualMemberCountProperty).GetInt32().Should().Be(3);
        var summaries = await ListPages.ReadAllAsync(admin, CampaignsRoutes.Segments, token);
        var summary = summaries.Single(row => row.GetProperty(IdProperty).GetGuid() == segmentId);
        summary.GetProperty(ManualMemberCountProperty).GetInt32().Should().Be(3);

        var campaignId = await CreateCampaignAsync(admin, await CreateTemplateAsync(admin, token), segmentId, token);
        await FreezeAsync(owner.OrganizationId, campaignId, admin, token);
        var recipients = await ReadRecipientContactIdsAsync(campaignId, token);
        recipients.Should().BeEquivalentTo(
            new[] { ruleContact, manualContact },
            "the hybrid segment is the union of rule matches and manual members, minus deleted, address-less and suppressed contacts");
        recipients.Should().NotContain(neither);
        recipients.Should().NotContain(suppressedContact);
        recipients.Should().NotContain(noEmailRule);
        recipients.Should().NotContain(deletedRule);
        recipients.Should().NotContain(noEmailManual);
    }

    private static ContactBody ContactAt(string name, bool withEmail = true) =>
        new("Name", name, withEmail ? name + EmailDomain : null, null, null, "DE", null, null, null, null);

    private static async Task<Guid> CreateTagAsync(HttpClient admin, string name, CancellationToken token)
    {
        var response = await admin.PostAsJsonAsync(CrmRoutes.Tags, new { name, colorIndex = TagColorIndex }, token);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await AuthTestClient.ReadJsonAsync(response, token)).GetProperty(IdProperty).GetGuid();
    }

    private static async Task AttachTagAsync(HttpClient admin, Guid contactId, Guid tagId, CancellationToken token)
    {
        var response = await admin.PostAsJsonAsync(
            IdentityApi.Route(CrmRoutes.ContactTags, contactId),
            new { tagIds = new[] { tagId } },
            token);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static async Task<Guid> CreateSegmentAsync(HttpClient admin, object definition, CancellationToken token)
    {
        var response = await admin.PostAsJsonAsync(
            CampaignsRoutes.Segments,
            new { name = $"Segment {Guid.CreateVersion7():N}", definition },
            token);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await AuthTestClient.ReadJsonAsync(response, token)).GetProperty(IdProperty).GetGuid();
    }

    private static async Task<JsonElement> GetSegmentAsync(HttpClient admin, Guid segmentId, CancellationToken token)
    {
        var response = await admin.GetAsync(IdentityApi.Route(CampaignsRoutes.SegmentById, segmentId), token);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return await AuthTestClient.ReadJsonAsync(response, token);
    }

    private static Task<HttpResponseMessage> AddMembersAsync(
        HttpClient client,
        Guid segmentId,
        IReadOnlyList<Guid> contactIds,
        CancellationToken token) =>
        client.PostAsJsonAsync(
            IdentityApi.Route(CampaignsRoutes.SegmentMembers, segmentId),
            new { contactIds },
            token);

    private static Task<HttpResponseMessage> RemoveMembersAsync(
        HttpClient client,
        Guid segmentId,
        IReadOnlyList<Guid> contactIds,
        CancellationToken token) =>
        client.PostAsJsonAsync(
            IdentityApi.Route(CampaignsRoutes.SegmentMembersRemove, segmentId),
            new { contactIds },
            token);

    private static async Task<JsonElement> PreviewAsync(
        HttpClient admin,
        object body,
        Guid? segmentId,
        CancellationToken token)
    {
        var url = segmentId is { } id
            ? $"{CampaignsRoutes.SegmentPreview}?segmentId={id:D}"
            : CampaignsRoutes.SegmentPreview;
        var response = await admin.PostAsJsonAsync(url, body, token);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return await AuthTestClient.ReadJsonAsync(response, token);
    }

    private static async Task<Guid> CreateTemplateAsync(HttpClient admin, CancellationToken token)
    {
        var response = await admin.PostAsJsonAsync(
            CampaignsRoutes.Templates,
            new
            {
                name = "Segment template",
                subjectLiquid = "Hello",
                bodyLiquid = "Hi {{ contact.first_name }}",
                locale = Locale,
            },
            token);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await AuthTestClient.ReadJsonAsync(response, token)).GetProperty(IdProperty).GetGuid();
    }

    private static async Task<Guid> CreateCampaignAsync(
        HttpClient admin,
        Guid templateId,
        Guid segmentId,
        CancellationToken token)
    {
        var response = await admin.PostAsJsonAsync(
            CampaignsRoutes.Campaigns,
            new
            {
                name = "Segment campaign",
                templateId,
                segmentId,
                holdoutShareBps = HoldoutShareBps,
                targetingMode = CampaignTargetingModes.All,
            },
            token);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await AuthTestClient.ReadJsonAsync(response, token)).GetProperty(IdProperty).GetGuid();
    }

    private async Task FreezeAsync(
        Guid organizationId,
        Guid campaignId,
        HttpClient admin,
        CancellationToken token)
    {
        var prepared = await admin.PostAsync(IdentityApi.Route(CampaignsRoutes.CampaignPrepare, campaignId), null, token);
        prepared.StatusCode.Should().Be(HttpStatusCode.Accepted);
        using var scope = _factory.Services.CreateScope();
        var job = scope.ServiceProvider.GetRequiredService<PrepareCampaignJob>();
        await job.ExecuteAsync(organizationId, campaignId, token);
        var review = await admin.GetAsync(IdentityApi.Route(CampaignsRoutes.CampaignReview, campaignId), token);
        review.StatusCode.Should().Be(HttpStatusCode.OK);
        (await AuthTestClient.ReadJsonAsync(review, token)).GetProperty(StatusProperty).GetString().Should().Be("ready");
    }

    private async Task<List<Guid>> ReadRecipientContactIdsAsync(Guid campaignId, CancellationToken token)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync(token);
        await using var command = new NpgsqlCommand(
            "SELECT contact_id FROM campaigns.recipients WHERE campaign_id = @campaign ORDER BY contact_id",
            connection);
        command.Parameters.AddWithValue("campaign", campaignId);
        await using var reader = await command.ExecuteReaderAsync(token);
        var ids = new List<Guid>();
        while (await reader.ReadAsync(token))
        {
            ids.Add(reader.GetGuid(0));
        }

        return ids;
    }

    private async Task InsertGeneratedMembersAsync(
        Guid organizationId,
        Guid segmentId,
        int count,
        CancellationToken token)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync(token);
        await using var command = new NpgsqlCommand(
            $"""
            INSERT INTO campaigns.{SegmentMembersTable} (organization_id, segment_id, contact_id, added_at)
            SELECT @org, @segment, gen_random_uuid(), now()
            FROM generate_series(1, @count)
            """,
            connection);
        command.Parameters.AddWithValue("org", organizationId);
        command.Parameters.AddWithValue("segment", segmentId);
        command.Parameters.AddWithValue("count", count);
        (await command.ExecuteNonQueryAsync(token)).Should().Be(count);
    }

    private async Task<HttpClient> CreateCustomMemberClientAsync(
        Guid organizationId,
        string permission,
        CancellationToken token)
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
