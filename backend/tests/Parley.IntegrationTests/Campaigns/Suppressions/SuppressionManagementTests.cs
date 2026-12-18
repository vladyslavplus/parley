using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Parley.Api.Controllers.Campaigns;
using Parley.Campaigns.Contracts.Audit;
using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Domain.Campaigns;
using Parley.Campaigns.Domain.Recipients;
using Parley.Campaigns.Domain.Sends;
using Parley.Campaigns.Domain.Suppressions;
using Parley.Campaigns.Persistence;
using Parley.Campaigns.Sending.Mail;
using Parley.Campaigns.Shared;
using Parley.Identity.Authorization.Seed;
using Parley.Identity.Domain.Audit;
using Parley.Identity.Persistence;
using Parley.Insights.Contracts.Scores;
using Parley.IntegrationTests.Campaigns.Send.Support;
using Parley.IntegrationTests.Crm.Support;
using Parley.IntegrationTests.Identity.Support;
using Parley.IntegrationTests.Infrastructure.Auth;
using Parley.IntegrationTests.Infrastructure.Fixtures;
using Parley.IntegrationTests.Infrastructure.Hosting;
using Parley.IntegrationTests.Outbox.Support;
using Parley.SharedKernel.Tenancy.Abstractions;
using Xunit;

namespace Parley.IntegrationTests.Campaigns.Suppressions;

/// <summary>
/// Manual suppression management: contact resolution, validation, list filters and keyset paging, permission and tenant
/// guards, audit trail, removal making a contact eligible again, and suppression application at prepare and send time.
/// </summary>
public sealed class SuppressionManagementTests(PostgresFixture postgres, MailpitFixture mailpit) : IAsyncLifetime
{
    private const string IdProperty = "id";
    private const string ContactIdProperty = "contactId";
    private const string EmailProperty = "email";
    private const string ReasonProperty = "reason";
    private const string SuppressedAtProperty = "suppressedAt";
    private const string ItemsProperty = "items";
    private const string NextCursorProperty = "nextCursor";
    private const string ManualEmailDomain = "@manual.example.test";
    private const int HoldoutShareBps = 1000;
    private const int ContactCount = 12;
    private const int SuppressionOffset = 1;

    private readonly RecordingCampaignMailSender _sender = new();

    private IdentityApiFactory _factory = null!;

    private string _connectionString = null!;

    public async ValueTask InitializeAsync()
    {
        await postgres.ResetDataAsync(TestContext.Current.CancellationToken);
        _connectionString = postgres.ConnectionString;
        var sender = _sender;
        _factory = new IdentityApiFactory(
            postgres,
            mailpit,
            extraServices: services =>
            {
                services.RemoveAll<ICampaignMailSender>();
                services.AddSingleton<ICampaignMailSender>(sender);
                services.RemoveAll<IScoreReader>();
                services.AddSingleton<IScoreReader, StubScoreReader>();
            });
    }

    public ValueTask DisposeAsync()
    {
        _factory.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task ManualSuppressions_CrudListFiltersPagingPermissionsTenantAndAudit()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var rep = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.SalesRepRoleId, token);
        using var repClient = CrmApi.Client(_factory, rep.AccessToken);
        var manager = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.SalesManagerRoleId, token);
        using var managerClient = CrmApi.Client(_factory, manager.AccessToken);
        var owner2 = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin2 = CrmApi.Client(_factory, owner2.AccessToken);

        (await repClient.GetAsync(CampaignsRoutes.Suppressions, token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await repClient.PostAsJsonAsync(CampaignsRoutes.Suppressions, new { email = "blocked@manual.example.test" }, token))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await managerClient.GetAsync(CampaignsRoutes.Suppressions, token)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await managerClient.PostAsJsonAsync(CampaignsRoutes.Suppressions, new { email = "blocked@manual.example.test" }, token))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var contactId = CrmApi.IdOf(await CrmApi.CreateContactAsync(
            admin,
            new ContactBody("Ada", "Lovelace", "contact" + ManualEmailDomain, null, null, null, null, null, null, null),
            token));
        var contactCreatedAt = _factory.Clock.GetUtcNow();
        var contactResponse = await admin.PostAsJsonAsync(
            CampaignsRoutes.Suppressions,
            new { email = "  Contact@Manual.Example.TEST  " },
            token);
        contactResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var contactView = await AuthTestClient.ReadJsonAsync(contactResponse, token);
        var contactSuppressionId = contactView.GetProperty(IdProperty).GetGuid();
        contactView.GetProperty(ContactIdProperty).GetGuid().Should().Be(contactId);
        contactView.GetProperty(EmailProperty).GetString().Should().Be("contact" + ManualEmailDomain);
        contactView.GetProperty(ReasonProperty).GetString().Should().Be(SuppressionReasons.Manual);
        contactView.GetProperty(SuppressedAtProperty).GetDateTimeOffset().UtcDateTime.Should().Be(contactCreatedAt.UtcDateTime);
        contactResponse.Headers.Location?.ToString().Should().EndWith($"{CampaignsRoutes.Suppressions}/{contactSuppressionId:D}");

        _factory.Clock.Advance(TimeSpan.FromMinutes(SuppressionOffset));
        var outsideResponse = await admin.PostAsJsonAsync(
            CampaignsRoutes.Suppressions,
            new { email = "outside" + ManualEmailDomain },
            token);
        outsideResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var outsideView = await AuthTestClient.ReadJsonAsync(outsideResponse, token);
        var outsideId = outsideView.GetProperty(IdProperty).GetGuid();
        outsideView.GetProperty(ContactIdProperty).ValueKind.Should().Be(JsonValueKind.Null);
        outsideView.GetProperty(EmailProperty).GetString().Should().Be("outside" + ManualEmailDomain);

        var duplicate = await admin.PostAsJsonAsync(
            CampaignsRoutes.Suppressions,
            new { email = "CONTACT" + ManualEmailDomain.ToUpperInvariant() },
            token);
        duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await CrmApi.ErrorCodeAsync(duplicate, token)).Should().Be(CampaignsErrorCodes.SuppressionAlreadyExists);

        foreach (var invalid in new[]
                 {
                     string.Empty,
                     "   ",
                     "not-an-email",
                     "Ada <contact" + ManualEmailDomain + ">",
                     new string('a', CampaignsLimits.EmailMaximumLength) + "@x.test",
                 })
        {
            var invalidResponse = await admin.PostAsJsonAsync(CampaignsRoutes.Suppressions, new { email = invalid }, token);
            invalidResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await CrmApi.ErrorCodeAsync(invalidResponse, token)).Should().Be(CampaignsErrorCodes.SuppressionEmailInvalid);
        }

        _factory.Clock.Advance(TimeSpan.FromMinutes(SuppressionOffset));
        var alphaResponse = await admin.PostAsJsonAsync(
            CampaignsRoutes.Suppressions,
            new { email = "alpha" + ManualEmailDomain },
            token);
        alphaResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var alphaId = (await AuthTestClient.ReadJsonAsync(alphaResponse, token)).GetProperty(IdProperty).GetGuid();

        _factory.Clock.Advance(TimeSpan.FromMinutes(SuppressionOffset));
        var zetaResponse = await admin.PostAsJsonAsync(
            CampaignsRoutes.Suppressions,
            new { email = "zeta" + ManualEmailDomain },
            token);
        zetaResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var zetaId = (await AuthTestClient.ReadJsonAsync(zetaResponse, token)).GetProperty(IdProperty).GetGuid();

        _factory.Clock.Advance(TimeSpan.FromMinutes(SuppressionOffset));
        var bounceId = await SeedSuppressionAsync(
            owner.OrganizationId,
            contactId: null,
            "bounce" + ManualEmailDomain,
            SuppressionReasons.HardBounce,
            _factory.Clock.GetUtcNow().UtcDateTime,
            token);

        var defaultPage = await ReadPageAsync(admin, CampaignsRoutes.Suppressions, token);
        var defaultItems = defaultPage.GetProperty(ItemsProperty).EnumerateArray().ToArray();
        defaultItems.Should().HaveCount(5);
        defaultItems.Select(item => item.GetProperty(EmailProperty).GetString()).Should().Equal(
            "bounce" + ManualEmailDomain,
            "zeta" + ManualEmailDomain,
            "alpha" + ManualEmailDomain,
            "outside" + ManualEmailDomain,
            "contact" + ManualEmailDomain);
        defaultItems.Select(item => item.GetProperty(SuppressedAtProperty).GetDateTimeOffset())
            .Should().BeInDescendingOrder();

        (await ReadAllEmailsAsync(admin, "sort=email&order=asc", token)).Should().Equal(
            "alpha" + ManualEmailDomain,
            "bounce" + ManualEmailDomain,
            "contact" + ManualEmailDomain,
            "outside" + ManualEmailDomain,
            "zeta" + ManualEmailDomain);
        (await ReadAllEmailsAsync(admin, "sort=suppressed_at&order=desc", token)).Should().Equal(
            "bounce" + ManualEmailDomain,
            "zeta" + ManualEmailDomain,
            "alpha" + ManualEmailDomain,
            "outside" + ManualEmailDomain,
            "contact" + ManualEmailDomain);
        (await ReadAllEmailsAsync(admin, "sort=email&order=desc", token)).Should().Equal(
            "zeta" + ManualEmailDomain,
            "outside" + ManualEmailDomain,
            "contact" + ManualEmailDomain,
            "bounce" + ManualEmailDomain,
            "alpha" + ManualEmailDomain);

        (await ReadPageAsync(admin, $"{CampaignsRoutes.Suppressions}?reason=manual", token))
            .GetProperty(ItemsProperty).GetArrayLength().Should().Be(4);
        var bounceFiltered = await ReadPageAsync(admin, $"{CampaignsRoutes.Suppressions}?reason=hard_bounce", token);
        bounceFiltered.GetProperty(ItemsProperty).EnumerateArray().Single()
            .GetProperty(EmailProperty).GetString().Should().Be("bounce" + ManualEmailDomain);
        (await admin.GetAsync($"{CampaignsRoutes.Suppressions}?reason=unknown", token)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var search = await ReadPageAsync(admin, $"{CampaignsRoutes.Suppressions}?q=ALPHA", token);
        search.GetProperty(ItemsProperty).EnumerateArray().Single()
            .GetProperty(EmailProperty).GetString().Should().Be("alpha" + ManualEmailDomain);
        (await admin.GetAsync($"{CampaignsRoutes.Suppressions}?sort=unknown", token)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await admin.GetAsync($"{CampaignsRoutes.Suppressions}?after=not-a-cursor", token)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await ReadPageAsync(admin2, CampaignsRoutes.Suppressions, token))
            .GetProperty(ItemsProperty).GetArrayLength().Should().Be(0);
        var tenant2Response = await admin2.PostAsJsonAsync(
            CampaignsRoutes.Suppressions,
            new { email = "tenant2" + ManualEmailDomain },
            token);
        tenant2Response.StatusCode.Should().Be(HttpStatusCode.Created);
        var tenant2Id = (await AuthTestClient.ReadJsonAsync(tenant2Response, token)).GetProperty(IdProperty).GetGuid();
        (await ReadPageAsync(admin, $"{CampaignsRoutes.Suppressions}?q=tenant2", token))
            .GetProperty(ItemsProperty).GetArrayLength().Should().Be(0);
        var crossDelete = await admin.DeleteAsync($"{CampaignsRoutes.Suppressions}/{tenant2Id:D}", token);
        crossDelete.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CrmApi.ErrorCodeAsync(crossDelete, token)).Should().Be(CampaignsErrorCodes.SuppressionNotFound);

        (await managerClient.DeleteAsync($"{CampaignsRoutes.Suppressions}/{contactSuppressionId:D}", token))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await admin.DeleteAsync($"{CampaignsRoutes.Suppressions}/{contactSuppressionId:D}", token))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        var deleteAgain = await admin.DeleteAsync($"{CampaignsRoutes.Suppressions}/{contactSuppressionId:D}", token);
        deleteAgain.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CrmApi.ErrorCodeAsync(deleteAgain, token)).Should().Be(CampaignsErrorCodes.SuppressionNotFound);
        (await ReadPageAsync(admin, $"{CampaignsRoutes.Suppressions}?q=contact", token))
            .GetProperty(ItemsProperty).GetArrayLength().Should().Be(0);

        var unsubscribedId = await SeedSuppressionAsync(
            owner.OrganizationId,
            contactId: null,
            "unsubscribed" + ManualEmailDomain,
            SuppressionReasons.Unsubscribed,
            _factory.Clock.GetUtcNow().UtcDateTime,
            token);
        var complaintId = await SeedSuppressionAsync(
            owner.OrganizationId,
            contactId: null,
            "complaint" + ManualEmailDomain,
            SuppressionReasons.Complaint,
            _factory.Clock.GetUtcNow().UtcDateTime,
            token);

        var unsubscribedDelete = await admin.DeleteAsync($"{CampaignsRoutes.Suppressions}/{unsubscribedId:D}", token);
        unsubscribedDelete.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await CrmApi.ErrorCodeAsync(unsubscribedDelete, token)).Should().Be(CampaignsErrorCodes.SuppressionNotRemovable);
        (await ReadSuppressionReasonAsync(owner.OrganizationId, unsubscribedId, token))
            .Should().Be(SuppressionReasons.Unsubscribed);

        var complaintDelete = await admin.DeleteAsync($"{CampaignsRoutes.Suppressions}/{complaintId:D}", token);
        complaintDelete.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await CrmApi.ErrorCodeAsync(complaintDelete, token)).Should().Be(CampaignsErrorCodes.SuppressionNotRemovable);
        (await ReadSuppressionReasonAsync(owner.OrganizationId, complaintId, token))
            .Should().Be(SuppressionReasons.Complaint);

        (await admin.DeleteAsync($"{CampaignsRoutes.Suppressions}/{bounceId:D}", token))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        await OutboxDelivery.DeliverDueAsync<CampaignsDbContext>(_factory.Services, token);
        var audits = await ReadAuditAsync(owner.OrganizationId, token);
        audits.Count(audit => audit.Action == CampaignsAuditActions.SuppressionAdded).Should().Be(4);
        var removedAudits = audits.Where(audit => audit.Action == CampaignsAuditActions.SuppressionRemoved).ToList();
        removedAudits.Should().HaveCount(2);
        removedAudits.Select(audit => audit.TargetId).Should().Contain([contactSuppressionId, bounceId]);
        removedAudits.Select(audit => audit.TargetId).Should().NotContain([unsubscribedId, complaintId]);
        audits.Where(audit => audit.Action == CampaignsAuditActions.SuppressionAdded)
            .Select(audit => audit.TargetId)
            .Should().Contain([contactSuppressionId, outsideId, alphaId, zetaId]);
    }

    [Fact]
    public async Task SuppressedAddresses_AreExcludedAtPrepare_RemovalRestoresEligibility_AndSendSkipsAllReasons()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var templateId = await CampaignSendHarness.CreateTemplateAsync(admin, token);

        var manualNullResponse = await admin.PostAsJsonAsync(
            CampaignsRoutes.Suppressions,
            new { email = $"member1{CampaignSendHarness.EmailDomain}" },
            token);
        manualNullResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        (await AuthTestClient.ReadJsonAsync(manualNullResponse, token))
            .GetProperty(ContactIdProperty).ValueKind.Should().Be(JsonValueKind.Null);
        await SeedSuppressionAsync(
            owner.OrganizationId,
            contactId: null,
            $"member2{CampaignSendHarness.EmailDomain}",
            SuppressionReasons.HardBounce,
            _factory.Clock.GetUtcNow().UtcDateTime,
            token);

        var contacts = new List<Guid>();
        for (var index = 0; index < ContactCount; index++)
        {
            contacts.Add(CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, CampaignSendHarness.ContactAt($"member{index}"), token)));
        }

        var contactSuppressionResponse = await admin.PostAsJsonAsync(
            CampaignsRoutes.Suppressions,
            new { email = $"member0{CampaignSendHarness.EmailDomain}" },
            token);
        contactSuppressionResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var contactSuppressionView = await AuthTestClient.ReadJsonAsync(contactSuppressionResponse, token);
        var contactSuppressionId = contactSuppressionView.GetProperty(IdProperty).GetGuid();
        contactSuppressionView.GetProperty(ContactIdProperty).GetGuid().Should().Be(contacts[0]);

        var campaign1Id = await CampaignSendHarness.CreateCampaignAsync(
            admin,
            templateId,
            HoldoutShareBps,
            CampaignTargetingModes.All,
            null,
            token);
        await CampaignSendHarness.PrepareAsync(_factory, admin, owner.OrganizationId, campaign1Id, token, minimumTreatment: 1);
        var campaign1Recipients = await CampaignSendHarness.ReadRecipientsAsync(_connectionString, campaign1Id, token);
        campaign1Recipients.Should().HaveCount(ContactCount - 3);
        campaign1Recipients.Select(row => row.ContactId).Should().NotContain([contacts[0], contacts[1], contacts[2]]);

        (await admin.DeleteAsync($"{CampaignsRoutes.Suppressions}/{contactSuppressionId:D}", token))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var campaign2Id = await CampaignSendHarness.CreateCampaignAsync(
            admin,
            templateId,
            HoldoutShareBps,
            CampaignTargetingModes.All,
            null,
            token);
        await CampaignSendHarness.PrepareAsync(
            _factory,
            admin,
            owner.OrganizationId,
            campaign2Id,
            token,
            minimumHoldout: 1,
            minimumTreatment: 5);
        var campaign2Recipients = await CampaignSendHarness.ReadRecipientsAsync(_connectionString, campaign2Id, token);
        campaign2Recipients.Should().HaveCount(ContactCount - 2);
        campaign2Recipients.Select(row => row.ContactId).Should().Contain(contacts[0]);
        campaign2Recipients.Select(row => row.ContactId).Should().NotContain([contacts[1], contacts[2]]);

        var targeted = campaign2Recipients
            .Where(row => row.Arm == HoldoutArms.Treatment && row.IsTargeted)
            .Select(row => row.ContactId)
            .ToList();
        targeted.Should().HaveCountGreaterThanOrEqualTo(3);
        var (first, second, third) = (targeted[0], targeted[1], targeted[2]);
        var emailByContact = Enumerable.Range(0, ContactCount)
            .ToDictionary(index => contacts[index], index => $"member{index}{CampaignSendHarness.EmailDomain}");

        var sendSuppression = await admin.PostAsJsonAsync(
            CampaignsRoutes.Suppressions,
            new { email = emailByContact[first] },
            token);
        sendSuppression.StatusCode.Should().Be(HttpStatusCode.Created);
        await SeedSuppressionAsync(
            owner.OrganizationId,
            contactId: null,
            emailByContact[second],
            SuppressionReasons.HardBounce,
            _factory.Clock.GetUtcNow().UtcDateTime,
            token);
        await SeedSuppressionAsync(
            owner.OrganizationId,
            contactId: null,
            emailByContact[third],
            SuppressionReasons.Manual,
            _factory.Clock.GetUtcNow().UtcDateTime,
            token);

        var started = await CampaignSendHarness.StartAsync(admin, campaign2Id, "suppression-send", token);
        started.StatusCode.Should().Be(HttpStatusCode.Accepted);
        await CampaignSendHarness.RunSendJobAsync(_factory, owner.OrganizationId, campaign2Id, token);

        var sends = await CampaignSendHarness.ReadSendRowsAsync(_connectionString, campaign2Id, token);
        foreach (var suppressed in new[] { first, second, third })
        {
            sends.Should().ContainSingle(row => row.ContactId == suppressed && row.Status == SendStatuses.SkippedSuppressed);
        }

        var suppressedAddresses = new[] { emailByContact[first], emailByContact[second], emailByContact[third] };
        _sender.Calls.Should().NotContain(call => suppressedAddresses.Contains(call.ToAddress, StringComparer.OrdinalIgnoreCase));
    }

    private static async Task<JsonElement> ReadPageAsync(HttpClient client, string path, CancellationToken cancellationToken)
    {
        var response = await client.GetAsync(path, cancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return await AuthTestClient.ReadJsonAsync(response, cancellationToken);
    }

    private async Task<List<string>> ReadAllEmailsAsync(HttpClient client, string query, CancellationToken cancellationToken)
    {
        const int limit = 2;
        var emails = new List<string>();
        string? after = null;
        for (var page = 0; page < 10; page++)
        {
            var path = after is null
                ? $"{CampaignsRoutes.Suppressions}?{query}&limit={limit}"
                : $"{CampaignsRoutes.Suppressions}?{query}&limit={limit}&after={Uri.EscapeDataString(after)}";
            var json = await ReadPageAsync(client, path, cancellationToken);
            emails.AddRange(json.GetProperty(ItemsProperty).EnumerateArray()
                .Select(item => item.GetProperty(EmailProperty).GetString()!));
            var next = json.GetProperty(NextCursorProperty);
            if (next.ValueKind == JsonValueKind.Null)
            {
                return emails;
            }

            after = next.GetString()!;
        }

        throw new InvalidOperationException("Pagination did not terminate.");
    }

    private async Task<Guid> SeedSuppressionAsync(
        Guid organizationId,
        Guid? contactId,
        string emailNormalized,
        string reason,
        DateTime suppressedAt,
        CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        var tenant = scope.ServiceProvider.GetRequiredService<IMutableTenantContext>();
        var dbContext = scope.ServiceProvider.GetRequiredService<CampaignsDbContext>();
        tenant.Set(organizationId);
        try
        {
            var suppression = new Suppression
            {
                OrganizationId = organizationId,
                ContactId = contactId,
                EmailNormalized = emailNormalized,
                Reason = reason,
                SuppressedAt = suppressedAt,
            };
            dbContext.Suppressions.Add(suppression);
            await dbContext.SaveChangesAsync(cancellationToken);
            return suppression.Id;
        }
        finally
        {
            tenant.Clear();
        }
    }

    private async Task<string?> ReadSuppressionReasonAsync(
        Guid organizationId,
        Guid suppressionId,
        CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        var tenant = scope.ServiceProvider.GetRequiredService<IMutableTenantContext>();
        var dbContext = scope.ServiceProvider.GetRequiredService<CampaignsDbContext>();
        tenant.Set(organizationId);
        try
        {
            return await dbContext.Suppressions
                .AsNoTracking()
                .Where(suppression => suppression.Id == suppressionId)
                .Select(suppression => suppression.Reason)
                .SingleOrDefaultAsync(cancellationToken);
        }
        finally
        {
            tenant.Clear();
        }
    }

    private async Task<List<AuditEvent>> ReadAuditAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        return await dbContext.AuditEvents
            .IgnoreQueryFilters()
            .Where(audit => audit.OrganizationId == organizationId
                && audit.TargetType == CampaignsAuditTargetTypes.Suppression)
            .ToListAsync(cancellationToken);
    }
}
