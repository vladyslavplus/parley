using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Parley.Api.Controllers.Campaigns;
using Parley.Campaigns.Contracts.Audit;
using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Domain.Suppressions;
using Parley.Campaigns.Domain.Webhooks;
using Parley.Campaigns.Persistence;
using Parley.Campaigns.Shared;
using Parley.Identity.Authorization.Seed;
using Parley.Identity.Domain.Audit;
using Parley.Identity.Persistence;
using Parley.IntegrationTests.Crm.Support;
using Parley.IntegrationTests.Identity.Support;
using Parley.IntegrationTests.Infrastructure.Auth;
using Parley.IntegrationTests.Infrastructure.Fixtures;
using Parley.IntegrationTests.Infrastructure.Hosting;
using Parley.IntegrationTests.Outbox.Support;
using Parley.SharedKernel.Localization;
using Parley.SharedKernel.Tenancy.Abstractions;
using Xunit;

namespace Parley.IntegrationTests.Campaigns.Webhooks;

/// <summary>
/// Administration and anonymous delivery of the signed email-events webhook: secret rotation through suppression
/// creation for bounces and complaints, deduplication, contact linking and backfill, uniform authentication failures
/// and payload validation.
/// </summary>
public sealed class DeliveryWebhookTests(PostgresFixture postgres, MailpitFixture mailpit) : IAsyncLifetime
{
    private const string ConfiguredProperty = "configured";
    private const string EnabledProperty = "enabled";
    private const string OrganizationIdProperty = "organizationId";
    private const string EndpointPathProperty = "endpointPath";
    private const string SecretPrefixProperty = "secretPrefix";
    private const string SecretRotatedAtProperty = "secretRotatedAt";
    private const string LastReceivedAtProperty = "lastReceivedAt";
    private const string TimestampHeaderProperty = "timestampHeader";
    private const string SignatureHeaderProperty = "signatureHeader";
    private const string ReplayWindowSecondsProperty = "replayWindowSeconds";
    private const string SecretProperty = "secret";
    private const string ConfigProperty = "config";
    private const string SuppressionIdProperty = "suppressionId";
    private const string DuplicateProperty = "duplicate";
    private const string CreatedProperty = "created";
    private const string ContactIdProperty = "contactId";
    private const string EmailDomain = "@hook.example.test";
    private const string Locale = "en";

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
    public async Task AdminConfiguresRotatesTogglesAndDeletesDeliveryWebhook_WithAuditAndPermissionGate()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var marketer = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.MarketerRoleId, token);
        using var marketerClient = CrmApi.Client(_factory, marketer.AccessToken);

        (await marketerClient.GetAsync(CampaignsRoutes.DeliveryWebhook, token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await marketerClient.PostAsync(CampaignsRoutes.DeliveryWebhookRotate, null, token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await marketerClient.PutAsJsonAsync(CampaignsRoutes.DeliveryWebhook, new { enabled = false }, token))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await marketerClient.DeleteAsync(CampaignsRoutes.DeliveryWebhook, token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var initial = await AuthTestClient.ReadJsonAsync(await admin.GetAsync(CampaignsRoutes.DeliveryWebhook, token), token);
        initial.GetProperty(ConfiguredProperty).GetBoolean().Should().BeFalse();
        initial.GetProperty(EnabledProperty).GetBoolean().Should().BeFalse();
        initial.GetProperty(OrganizationIdProperty).GetGuid().Should().Be(owner.OrganizationId);
        initial.GetProperty(EndpointPathProperty).GetString().Should().Be(DeliveryWebhookEndpoints.IngestPath(owner.OrganizationId));
        initial.GetProperty(SecretPrefixProperty).ValueKind.Should().Be(JsonValueKind.Null);
        initial.GetProperty(SecretRotatedAtProperty).ValueKind.Should().Be(JsonValueKind.Null);
        initial.GetProperty(LastReceivedAtProperty).ValueKind.Should().Be(JsonValueKind.Null);
        initial.GetProperty(TimestampHeaderProperty).GetString().Should().Be(DeliveryWebhookHeaders.TimestampHeader);
        initial.GetProperty(SignatureHeaderProperty).GetString().Should().Be(DeliveryWebhookHeaders.SignatureHeader);
        initial.GetProperty(ReplayWindowSecondsProperty).GetInt32().Should().Be(300);
        initial.TryGetProperty(SecretProperty, out _).Should().BeFalse();

        var firstRotate = await admin.PostAsync(CampaignsRoutes.DeliveryWebhookRotate, null, token);
        firstRotate.StatusCode.Should().Be(HttpStatusCode.OK);
        var firstJson = await AuthTestClient.ReadJsonAsync(firstRotate, token);
        var firstSecret = firstJson.GetProperty(SecretProperty).GetString()!;
        firstSecret.Should().StartWith(DeliveryWebhookHeaders.SecretPrefixTag);
        firstSecret.Should().HaveLength(70);
        var firstConfig = firstJson.GetProperty(ConfigProperty);
        firstConfig.GetProperty(ConfiguredProperty).GetBoolean().Should().BeTrue();
        firstConfig.GetProperty(EnabledProperty).GetBoolean().Should().BeTrue();
        firstConfig.GetProperty(EndpointPathProperty).GetString().Should().Be(DeliveryWebhookEndpoints.IngestPath(owner.OrganizationId));
        firstConfig.GetProperty(SecretPrefixProperty).GetString().Should().Be(firstSecret[..12]);
        firstConfig.GetProperty(SecretRotatedAtProperty).GetString().Should().NotBeNullOrWhiteSpace();
        firstConfig.GetProperty(LastReceivedAtProperty).ValueKind.Should().Be(JsonValueKind.Null);

        var read = await admin.GetAsync(CampaignsRoutes.DeliveryWebhook, token);
        var readText = await read.Content.ReadAsStringAsync(token);
        readText.Should().NotContain(firstSecret);
        using (var readJson = JsonDocument.Parse(readText))
        {
            readJson.RootElement.GetProperty(SecretPrefixProperty).GetString().Should().Be(firstSecret[..12]);
            readJson.RootElement.TryGetProperty(SecretProperty, out _).Should().BeFalse();
        }

        var secondRotate = await admin.PostAsync(CampaignsRoutes.DeliveryWebhookRotate, null, token);
        secondRotate.StatusCode.Should().Be(HttpStatusCode.OK);
        var secondSecret = (await AuthTestClient.ReadJsonAsync(secondRotate, token)).GetProperty(SecretProperty).GetString()!;
        secondSecret.Should().NotBe(firstSecret);

        var disabled = await admin.PutAsJsonAsync(CampaignsRoutes.DeliveryWebhook, new { enabled = false }, token);
        disabled.StatusCode.Should().Be(HttpStatusCode.OK);
        (await AuthTestClient.ReadJsonAsync(disabled, token)).GetProperty(EnabledProperty).GetBoolean().Should().BeFalse();
        var enabled = await admin.PutAsJsonAsync(CampaignsRoutes.DeliveryWebhook, new { enabled = true }, token);
        enabled.StatusCode.Should().Be(HttpStatusCode.OK);
        (await AuthTestClient.ReadJsonAsync(enabled, token)).GetProperty(EnabledProperty).GetBoolean().Should().BeTrue();

        var owner2 = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin2 = CrmApi.Client(_factory, owner2.AccessToken);
        var otherOrganization = await AuthTestClient.ReadJsonAsync(await admin2.GetAsync(CampaignsRoutes.DeliveryWebhook, token), token);
        otherOrganization.GetProperty(ConfiguredProperty).GetBoolean().Should().BeFalse();

        (await admin.DeleteAsync(CampaignsRoutes.DeliveryWebhook, token)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var afterDelete = await admin.GetAsync(CampaignsRoutes.DeliveryWebhook, token);
        (await AuthTestClient.ReadJsonAsync(afterDelete, token)).GetProperty(ConfiguredProperty).GetBoolean().Should().BeFalse();
        var deleteAgain = await admin.DeleteAsync(CampaignsRoutes.DeliveryWebhook, token);
        deleteAgain.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CrmApi.ErrorCodeAsync(deleteAgain, token)).Should().Be(CampaignsErrorCodes.DeliveryWebhookNotFound);
        var updateMissing = await admin.PutAsJsonAsync(CampaignsRoutes.DeliveryWebhook, new { enabled = true }, token);
        updateMissing.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CrmApi.ErrorCodeAsync(updateMissing, token)).Should().Be(CampaignsErrorCodes.DeliveryWebhookNotFound);

        await OutboxDelivery.DeliverDueAsync<CampaignsDbContext>(_factory.Services, token);
        var audits = await ReadAuditAsync(owner.OrganizationId, CampaignsAuditTargetTypes.DeliveryWebhook, token);
        audits.Count(audit => audit.Action == CampaignsAuditActions.DeliveryWebhookSecretRotated).Should().Be(2);
        audits.Count(audit => audit.Action == CampaignsAuditActions.DeliveryWebhookUpdated).Should().Be(2);
        audits.Count(audit => audit.Action == CampaignsAuditActions.DeliveryWebhookDeleted).Should().Be(1);
    }

    [Fact]
    public async Task SignedWebhook_SuppressesBounceAndComplaint_ResolvesContact_BackfillsAndDeduplicates()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var secret = await ConfigureWebhookAsync(admin, token);
        var contactEmail = "bounce" + EmailDomain;
        var contactId = CrmApi.IdOf(await CrmApi.CreateContactAsync(
            admin,
            new ContactBody("Grace", "Hopper", contactEmail, null, null, null, null, null, null, null),
            token));
        using var anonymous = AuthTestClient.CreateClient(_factory, CultureCodes.English);
        var occurredAt = WholeSecond(_factory.Clock.GetUtcNow().AddHours(-1));

        var first = await SendSignedAsync(
            anonymous,
            owner.OrganizationId,
            secret,
            new
            {
                eventId = "evt-1",
                eventType = DeliveryWebhookEventTypes.HardBounce,
                email = contactEmail.ToUpperInvariant(),
                occurredAt,
            },
            token);
        first.StatusCode.Should().Be(HttpStatusCode.Created);
        var firstReceipt = await AuthTestClient.ReadJsonAsync(first, token);
        var suppressionId = firstReceipt.GetProperty(SuppressionIdProperty).GetGuid();
        firstReceipt.GetProperty(DuplicateProperty).GetBoolean().Should().BeFalse();
        firstReceipt.GetProperty(CreatedProperty).GetBoolean().Should().BeTrue();
        first.Headers.Location?.ToString().Should().EndWith($"{CampaignsRoutes.Suppressions}/{suppressionId:D}");

        var bounce = await ReadSuppressionAsync(owner.OrganizationId, suppressionId, token);
        bounce.ContactId.Should().Be(contactId);
        bounce.EmailNormalized.Should().Be(contactEmail);
        bounce.Reason.Should().Be(SuppressionReasons.HardBounce);
        bounce.SuppressedAt.Should().Be(occurredAt.UtcDateTime);
        (await ReadLastReceivedInstantAsync(owner.OrganizationId, token)).Should().BeCloseTo(_factory.Clock.GetUtcNow().UtcDateTime, TimeSpan.FromMilliseconds(1));
        (await ReadEventsAsync(owner.OrganizationId, token)).Should().ContainSingle(row =>
            row.ExternalEventId == "evt-1" && row.EventType == DeliveryWebhookEventTypes.HardBounce && row.EmailNormalized == contactEmail);

        _factory.Clock.Advance(TimeSpan.FromMinutes(1));
        var duplicate = await SendSignedAsync(
            anonymous,
            owner.OrganizationId,
            secret,
            new
            {
                eventId = "evt-1",
                eventType = DeliveryWebhookEventTypes.HardBounce,
                email = contactEmail.ToUpperInvariant(),
                occurredAt,
            },
            token);
        duplicate.StatusCode.Should().Be(HttpStatusCode.OK);
        var duplicateReceipt = await AuthTestClient.ReadJsonAsync(duplicate, token);
        duplicateReceipt.GetProperty(SuppressionIdProperty).GetGuid().Should().Be(suppressionId);
        duplicateReceipt.GetProperty(DuplicateProperty).GetBoolean().Should().BeTrue();
        duplicateReceipt.GetProperty(CreatedProperty).GetBoolean().Should().BeFalse();
        (await ReadSuppressionCountAsync(owner.OrganizationId, token)).Should().Be(1);
        (await ReadEventsAsync(owner.OrganizationId, token)).Should().ContainSingle();
        (await ReadLastReceivedInstantAsync(owner.OrganizationId, token)).Should().BeCloseTo(_factory.Clock.GetUtcNow().UtcDateTime, TimeSpan.FromMilliseconds(1));

        _factory.Clock.Advance(TimeSpan.FromMinutes(1));
        var alreadySuppressed = await SendSignedAsync(
            anonymous,
            owner.OrganizationId,
            secret,
            new
            {
                eventId = "evt-2",
                eventType = DeliveryWebhookEventTypes.Complaint,
                email = contactEmail,
            },
            token);
        alreadySuppressed.StatusCode.Should().Be(HttpStatusCode.OK);
        var alreadyReceipt = await AuthTestClient.ReadJsonAsync(alreadySuppressed, token);
        alreadyReceipt.GetProperty(SuppressionIdProperty).GetGuid().Should().Be(suppressionId);
        alreadyReceipt.GetProperty(DuplicateProperty).GetBoolean().Should().BeFalse();
        alreadyReceipt.GetProperty(CreatedProperty).GetBoolean().Should().BeFalse();
        (await ReadSuppressionAsync(owner.OrganizationId, suppressionId, token)).Reason.Should().Be(SuppressionReasons.HardBounce);
        (await ReadSuppressionCountAsync(owner.OrganizationId, token)).Should().Be(1);
        (await ReadEventsAsync(owner.OrganizationId, token)).Should().HaveCount(2);

        _factory.Clock.Advance(TimeSpan.FromMinutes(1));
        var externalEmail = "external" + EmailDomain;
        var external = await SendSignedAsync(
            anonymous,
            owner.OrganizationId,
            secret,
            new
            {
                eventId = "evt-3",
                eventType = DeliveryWebhookEventTypes.Complaint,
                email = externalEmail,
            },
            token);
        external.StatusCode.Should().Be(HttpStatusCode.Created);
        var externalReceipt = await AuthTestClient.ReadJsonAsync(external, token);
        var externalSuppressionId = externalReceipt.GetProperty(SuppressionIdProperty).GetGuid();
        externalReceipt.GetProperty(DuplicateProperty).GetBoolean().Should().BeFalse();
        externalReceipt.GetProperty(CreatedProperty).GetBoolean().Should().BeTrue();
        var externalSuppression = await ReadSuppressionAsync(owner.OrganizationId, externalSuppressionId, token);
        externalSuppression.ContactId.Should().BeNull();
        externalSuppression.Reason.Should().Be(SuppressionReasons.Complaint);

        _factory.Clock.Advance(TimeSpan.FromMinutes(1));
        var externalContactId = CrmApi.IdOf(await CrmApi.CreateContactAsync(
            admin,
            new ContactBody("Linus", "Torvalds", externalEmail, null, null, null, null, null, null, null),
            token));
        var backfill = await SendSignedAsync(
            anonymous,
            owner.OrganizationId,
            secret,
            new
            {
                eventId = "evt-4",
                eventType = DeliveryWebhookEventTypes.Complaint,
                email = externalEmail.ToUpperInvariant(),
            },
            token);
        backfill.StatusCode.Should().Be(HttpStatusCode.OK);
        var backfillReceipt = await AuthTestClient.ReadJsonAsync(backfill, token);
        backfillReceipt.GetProperty(SuppressionIdProperty).GetGuid().Should().Be(externalSuppressionId);
        backfillReceipt.GetProperty(DuplicateProperty).GetBoolean().Should().BeFalse();
        backfillReceipt.GetProperty(CreatedProperty).GetBoolean().Should().BeFalse();
        (await ReadSuppressionAsync(owner.OrganizationId, externalSuppressionId, token)).ContactId.Should().Be(externalContactId);
        (await ReadSuppressionCountAsync(owner.OrganizationId, token)).Should().Be(2);
        (await ReadEventsAsync(owner.OrganizationId, token)).Should().HaveCount(4);

        await OutboxDelivery.DeliverDueAsync<CampaignsDbContext>(_factory.Services, token);
        var audits = await ReadAuditAsync(owner.OrganizationId, CampaignsAuditTargetTypes.Suppression, token);
        var added = audits.Where(audit => audit.Action == CampaignsAuditActions.SuppressionAdded).ToList();
        added.Should().HaveCount(2);
        added.Should().OnlyContain(audit => audit.ActorUserId == null);
        added.Select(audit => audit.TargetId).Should().Contain([suppressionId, externalSuppressionId]);
    }

    [Fact]
    public async Task SignedWebhook_RejectsAuthenticationAndPayloadFailures_WithStableCodes()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var secret = await ConfigureWebhookAsync(admin, token);
        using var anonymous = AuthTestClient.CreateClient(_factory, CultureCodes.English);
        var validPayload = new
        {
            eventId = "evt-auth",
            eventType = DeliveryWebhookEventTypes.HardBounce,
            email = "auth" + EmailDomain,
        };

        await AssertUnauthorizedAsync(
            await SendSignedAsync(anonymous, Guid.CreateVersion7(), secret, validPayload, token),
            token);
        await AssertUnauthorizedAsync(
            await SendSignedAsync(anonymous, owner.OrganizationId, secret, validPayload, token, signatureSecret: "whsec_" + new string('0', 64)),
            token);
        var expiredTimestamp = _factory.Clock.GetUtcNow().AddMinutes(-10).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        await AssertUnauthorizedAsync(
            await SendSignedAsync(anonymous, owner.OrganizationId, secret, validPayload, token, timestampOverride: expiredTimestamp),
            token);
        await AssertUnauthorizedAsync(
            await anonymous.PostAsJsonAsync(DeliveryWebhookEndpoints.IngestPath(owner.OrganizationId), validPayload, token),
            token);

        var owner2 = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin2 = CrmApi.Client(_factory, owner2.AccessToken);
        var secret2 = await ConfigureWebhookAsync(admin2, token);
        await AssertUnauthorizedAsync(
            await SendSignedAsync(anonymous, owner.OrganizationId, secret2, validPayload, token),
            token);
        await AssertUnauthorizedAsync(
            await SendSignedAsync(anonymous, owner2.OrganizationId, secret, validPayload, token),
            token);

        (await admin.PutAsJsonAsync(CampaignsRoutes.DeliveryWebhook, new { enabled = false }, token))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        await AssertUnauthorizedAsync(
            await SendSignedAsync(anonymous, owner.OrganizationId, secret, validPayload, token),
            token);
        (await admin.PutAsJsonAsync(CampaignsRoutes.DeliveryWebhook, new { enabled = true }, token))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        (await ReadEventsAsync(owner.OrganizationId, token)).Should().BeEmpty();
        (await ReadSuppressionCountAsync(owner.OrganizationId, token)).Should().Be(0);

        var invalidPayloads = new[]
        {
            "{",
            "{}",
            JsonSerializer.Serialize(new
            {
                eventId = new string('e', CampaignsLimits.DeliveryWebhookEventIdMaximumLength + 1),
                eventType = DeliveryWebhookEventTypes.HardBounce,
                email = "auth" + EmailDomain,
            }),
            JsonSerializer.Serialize(new { eventId = "evt-bad-type", eventType = "opened", email = "auth" + EmailDomain }),
            JsonSerializer.Serialize(new { eventId = "evt-bad-email", eventType = DeliveryWebhookEventTypes.HardBounce, email = "Name <auth@example.test>" }),
            JsonSerializer.Serialize(new
            {
                eventId = "evt-future",
                eventType = DeliveryWebhookEventTypes.Complaint,
                email = "auth" + EmailDomain,
                occurredAt = _factory.Clock.GetUtcNow().AddMinutes(10),
            }),
        };
        foreach (var invalidPayload in invalidPayloads)
        {
            var invalidResponse = await SendSignedRawAsync(anonymous, owner.OrganizationId, secret, invalidPayload, token);
            invalidResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await CrmApi.ErrorCodeAsync(invalidResponse, token)).Should().Be(CampaignsErrorCodes.DeliveryWebhookPayloadInvalid);
        }

        var oversizedBody = new string('a', CampaignsLimits.DeliveryWebhookMaximumBodyBytes + 1);
        var oversized = await SendSignedRawAsync(anonymous, owner.OrganizationId, secret, oversizedBody, token);
        oversized.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);

        (await ReadEventsAsync(owner.OrganizationId, token)).Should().BeEmpty();
        (await ReadSuppressionCountAsync(owner.OrganizationId, token)).Should().Be(0);
    }

    private static DateTimeOffset WholeSecond(DateTimeOffset instant) =>
        new(instant.Year, instant.Month, instant.Day, instant.Hour, instant.Minute, instant.Second, TimeSpan.Zero);

    private async Task<string> ConfigureWebhookAsync(HttpClient admin, CancellationToken cancellationToken)
    {
        var response = await admin.PostAsync(CampaignsRoutes.DeliveryWebhookRotate, null, cancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await AuthTestClient.ReadJsonAsync(response, cancellationToken)).GetProperty(SecretProperty).GetString()!;
    }

    private async Task<HttpResponseMessage> SendSignedAsync(
        HttpClient client,
        Guid organizationId,
        string secret,
        object payload,
        CancellationToken cancellationToken,
        string? timestampOverride = null,
        string? signatureSecret = null)
    {
        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        return await SendSignedRawAsync(client, organizationId, secret, json, cancellationToken, timestampOverride, signatureSecret);
    }

    private async Task<HttpResponseMessage> SendSignedRawAsync(
        HttpClient client,
        Guid organizationId,
        string secret,
        string rawBody,
        CancellationToken cancellationToken,
        string? timestampOverride = null,
        string? signatureSecret = null)
    {
        var bytes = Encoding.UTF8.GetBytes(rawBody);
        var timestamp = timestampOverride
            ?? _factory.Clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var signature = DeliveryWebhookSignature.Compute(signatureSecret ?? secret, timestamp, bytes);
        using var request = new HttpRequestMessage(HttpMethod.Post, DeliveryWebhookEndpoints.IngestPath(organizationId))
        {
            Content = new ByteArrayContent(bytes),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.TryAddWithoutValidation(DeliveryWebhookHeaders.TimestampHeader, timestamp);
        request.Headers.TryAddWithoutValidation(DeliveryWebhookHeaders.SignatureHeader, signature);
        return await client.SendAsync(request, cancellationToken);
    }

    private static async Task AssertUnauthorizedAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await CrmApi.ErrorCodeAsync(response, cancellationToken)).Should().Be(CampaignsErrorCodes.DeliveryWebhookUnauthorized);
    }

    private async Task<Suppression> ReadSuppressionAsync(Guid organizationId, Guid suppressionId, CancellationToken cancellationToken) =>
        await ReadAsync(organizationId, dbContext => dbContext.Suppressions
            .AsNoTracking()
            .SingleAsync(row => row.Id == suppressionId, cancellationToken));

    private async Task<int> ReadSuppressionCountAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await ReadAsync(organizationId, dbContext => dbContext.Suppressions.CountAsync(cancellationToken));

    private async Task<List<DeliveryWebhookEvent>> ReadEventsAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await ReadAsync(organizationId, dbContext => dbContext.DeliveryWebhookEvents
            .AsNoTracking()
            .OrderBy(row => row.CreatedAt)
            .ToListAsync(cancellationToken));

    private async Task<DateTime> ReadLastReceivedInstantAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var value = await ReadAsync(organizationId, dbContext => dbContext.DeliveryWebhooks
            .AsNoTracking()
            .Select(row => row.LastReceivedAt)
            .SingleAsync(cancellationToken));
        value.Should().NotBeNull();
        return value!.Value;
    }

    private async Task<T> ReadAsync<T>(Guid organizationId, Func<CampaignsDbContext, Task<T>> read)
    {
        using var scope = _factory.Services.CreateScope();
        var tenant = scope.ServiceProvider.GetRequiredService<IMutableTenantContext>();
        var dbContext = scope.ServiceProvider.GetRequiredService<CampaignsDbContext>();
        tenant.Set(organizationId);
        try
        {
            return await read(dbContext);
        }
        finally
        {
            tenant.Clear();
        }
    }

    private async Task<List<AuditEvent>> ReadAuditAsync(Guid organizationId, string targetType, CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        return await dbContext.AuditEvents
            .IgnoreQueryFilters()
            .Where(audit => audit.OrganizationId == organizationId && audit.TargetType == targetType)
            .ToListAsync(cancellationToken);
    }
}
