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
using Parley.Api.Controllers.Crm;
using Parley.Campaigns.Domain.Campaigns;
using Parley.Campaigns.Domain.Recipients;
using Parley.Campaigns.Features.Campaigns.Attribution;
using Parley.Campaigns.Features.Campaigns.Attribution.Refresh;
using Parley.Campaigns.Persistence;
using Parley.Crm.Contracts.Audit;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Contracts.Events;
using Parley.Crm.Domain.Activities;
using Parley.Crm.Domain.Contacts;
using Parley.Crm.Domain.Orders;
using Parley.Crm.Domain.Webhooks;
using Parley.Crm.Persistence;
using Parley.Identity.Authorization.Seed;
using Parley.Identity.Domain.Organizations;
using Parley.Identity.Persistence;
using Parley.IntegrationTests.Campaigns.Send.Support;
using Parley.IntegrationTests.Crm.Support;
using Parley.IntegrationTests.Identity.Support;
using Parley.IntegrationTests.Infrastructure.Auth;
using Parley.IntegrationTests.Infrastructure.Fixtures;
using Parley.IntegrationTests.Infrastructure.Hosting;
using Parley.IntegrationTests.Outbox.Support;
using Parley.SharedKernel.Localization;
using Parley.SharedKernel.Outbox.Messages;
using Parley.SharedKernel.Tenancy.Abstractions;
using Xunit;

namespace Parley.IntegrationTests.Crm.Webhooks;

/// <summary>
/// Administration and anonymous delivery of the signed order webhook, from secret rotation through order recording,
/// replay idempotency and uniform authentication failures to a live conversion reaching campaign results.
/// </summary>
public sealed class OrderWebhookTests(PostgresFixture postgres, MailpitFixture mailpit) : IAsyncLifetime
{
    private const string ExternalRefProperty = "externalRef";
    private const string OrderIdProperty = "orderId";
    private const string DuplicateProperty = "duplicate";
    private const string SigningSecretProperty = "signingSecret";
    private const string ConfigProperty = "config";
    private const string ConfiguredProperty = "configured";
    private const string EnabledProperty = "enabled";
    private const string EndpointPathProperty = "endpointPath";
    private const string SecretPrefixProperty = "secretPrefix";
    private const string SecretRotatedAtProperty = "secretRotatedAt";
    private const string LastReceivedAtProperty = "lastReceivedAt";
    private const string TimestampHeaderProperty = "timestampHeader";
    private const string SignatureHeaderProperty = "signatureHeader";
    private const string ReplayWindowSecondsProperty = "replayWindowSeconds";
    private const string SourceProperty = "source";
    private const string CurrencyProperty = "currency";
    private const string TotalAmountProperty = "totalAmount";
    private const string IsCancellationProperty = "isCancellation";
    private const string CancelledOrderIdProperty = "cancelledOrderId";
    private const string ContactIdProperty = "contactId";
    private const string CodeProperty = "code";
    private const string OrderWebhookPathPrefix = "webhooks/orders/";
    private const string SharedContactExternalRef = "shared-contact-ref";
    private const string MissingExternalRef = "missing-contact-ref";
    private const string EmailDomain = "@hook.example.test";
    private const string Locale = "en";
    private const int AttributionWindowDays = 14;
    private const int HoldoutShareBps = 5000;
    private const decimal LiveOrderTotal = 75m;
    private const int ParallelDeliveryCount = 8;
    private static readonly TimeSpan AttributionRefreshAdvance = TimeSpan.FromMinutes(5);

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
    public async Task AdminConfiguresRotatesTogglesAndDeletesTheWebhook_WithAuditAndPermissionGate()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var rep = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.SalesRepRoleId, token);
        using var repClient = CrmApi.Client(_factory, rep.AccessToken);

        (await repClient.GetAsync(CrmRoutes.OrderWebhook, token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await repClient.PostAsync(CrmRoutes.OrderWebhookRotate, null, token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var initial = await AuthTestClient.ReadJsonAsync(await admin.GetAsync(CrmRoutes.OrderWebhook, token), token);
        initial.GetProperty(ConfiguredProperty).GetBoolean().Should().BeFalse();
        initial.GetProperty(EnabledProperty).GetBoolean().Should().BeFalse();
        initial.GetProperty(EndpointPathProperty).GetString().Should().Be($"{OrderWebhookPathPrefix}{owner.OrganizationId:D}");
        initial.GetProperty(TimestampHeaderProperty).GetString().Should().Be(OrderWebhookHeaders.TimestampHeader);
        initial.GetProperty(SignatureHeaderProperty).GetString().Should().Be(OrderWebhookHeaders.SignatureHeader);
        initial.GetProperty(ReplayWindowSecondsProperty).GetInt32().Should().Be(300);
        initial.TryGetProperty(SigningSecretProperty, out _).Should().BeFalse();

        var firstRotate = await admin.PostAsync(CrmRoutes.OrderWebhookRotate, null, token);
        firstRotate.StatusCode.Should().Be(HttpStatusCode.OK);
        var firstJson = await AuthTestClient.ReadJsonAsync(firstRotate, token);
        var firstSecret = firstJson.GetProperty(SigningSecretProperty).GetString()!;
        firstSecret.Should().StartWith(OrderWebhookHeaders.SecretPrefixTag);
        firstSecret.Should().HaveLength(70);
        var firstConfig = firstJson.GetProperty(ConfigProperty);
        firstConfig.GetProperty(ConfiguredProperty).GetBoolean().Should().BeTrue();
        firstConfig.GetProperty(EnabledProperty).GetBoolean().Should().BeTrue();
        firstConfig.GetProperty(EndpointPathProperty).GetString().Should().Be($"{OrderWebhookPathPrefix}{owner.OrganizationId:D}");
        firstConfig.GetProperty(SecretPrefixProperty).GetString().Should().Be(firstSecret[..12]);
        firstConfig.TryGetProperty(SecretRotatedAtProperty, out var rotatedAt).Should().BeTrue();
        rotatedAt.GetString().Should().NotBeNullOrWhiteSpace();
        firstConfig.GetProperty(LastReceivedAtProperty).ValueKind.Should().Be(JsonValueKind.Null);

        var read = await admin.GetAsync(CrmRoutes.OrderWebhook, token);
        var readText = await read.Content.ReadAsStringAsync(token);
        readText.Should().NotContain(firstSecret);
        using var readJson = JsonDocument.Parse(readText);
        readJson.RootElement.GetProperty(SecretPrefixProperty).GetString().Should().Be(firstSecret[..12]);
        readJson.RootElement.TryGetProperty(SigningSecretProperty, out _).Should().BeFalse();

        var secondRotate = await admin.PostAsync(CrmRoutes.OrderWebhookRotate, null, token);
        secondRotate.StatusCode.Should().Be(HttpStatusCode.OK);
        var secondSecret = (await AuthTestClient.ReadJsonAsync(secondRotate, token)).GetProperty(SigningSecretProperty).GetString()!;
        secondSecret.Should().NotBe(firstSecret);

        var disabled = await admin.PutAsJsonAsync(CrmRoutes.OrderWebhook, new { enabled = false }, token);
        disabled.StatusCode.Should().Be(HttpStatusCode.OK);
        (await AuthTestClient.ReadJsonAsync(disabled, token)).GetProperty(EnabledProperty).GetBoolean().Should().BeFalse();
        var enabled = await admin.PutAsJsonAsync(CrmRoutes.OrderWebhook, new { enabled = true }, token);
        enabled.StatusCode.Should().Be(HttpStatusCode.OK);
        (await AuthTestClient.ReadJsonAsync(enabled, token)).GetProperty(EnabledProperty).GetBoolean().Should().BeTrue();

        (await admin.DeleteAsync(CrmRoutes.OrderWebhook, token)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var afterDelete = await admin.GetAsync(CrmRoutes.OrderWebhook, token);
        (await AuthTestClient.ReadJsonAsync(afterDelete, token)).GetProperty(ConfiguredProperty).GetBoolean().Should().BeFalse();
        var deleteAgain = await admin.DeleteAsync(CrmRoutes.OrderWebhook, token);
        deleteAgain.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CrmApi.ErrorCodeAsync(deleteAgain, token)).Should().Be(CrmErrorCodes.OrderWebhookNotConfigured);
        var updateMissing = await admin.PutAsJsonAsync(CrmRoutes.OrderWebhook, new { enabled = true }, token);
        updateMissing.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CrmApi.ErrorCodeAsync(updateMissing, token)).Should().Be(CrmErrorCodes.OrderWebhookNotConfigured);

        await OutboxDelivery.DeliverDueAsync<CrmDbContext>(_factory.Services, token);
        var actions = await ReadAuditActionsAsync(owner.OrganizationId, token);
        actions.Count(action => action == CrmAuditActions.OrderWebhookSecretRotated).Should().Be(2);
        actions.Count(action => action == CrmAuditActions.OrderWebhookUpdated).Should().Be(2);
        actions.Count(action => action == CrmAuditActions.OrderWebhookDeleted).Should().Be(1);
    }

    [Fact]
    public async Task SignedWebhook_RecordsOrderWithTimelineLastOrderAndEvent()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var secret = await ConfigureWebhookAsync(admin, token);
        var contactBody = ContactFaker.Create();
        var contactId = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, contactBody, token));
        var orderedAt = WholeSecond(_factory.Clock.GetUtcNow().AddHours(-2));
        using var anonymous = AuthTestClient.CreateClient(_factory, CultureCodes.English);

        var response = await SendSignedAsync(
            anonymous,
            owner.OrganizationId,
            secret,
            new
            {
                externalRef = "WEB-1",
                orderedAt,
                totalAmount = 42.5m,
                lineCount = 2,
                contactEmail = contactBody.Email!.ToUpperInvariant(),
            },
            token);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var receipt = await AuthTestClient.ReadJsonAsync(response, token);
        var orderId = receipt.GetProperty(OrderIdProperty).GetGuid();
        receipt.GetProperty(DuplicateProperty).GetBoolean().Should().BeFalse();

        var order = await AuthTestClient.ReadJsonAsync(await admin.GetAsync(IdentityApi.Route(CrmRoutes.OrderById, orderId), token), token);
        order.GetProperty(SourceProperty).GetString().Should().Be(OrderSources.Webhook);
        order.GetProperty(CurrencyProperty).GetString().Should().Be(OrganizationDefaults.Currency);
        order.GetProperty(TotalAmountProperty).GetDecimal().Should().Be(42.5m);
        order.GetProperty(ContactIdProperty).GetGuid().Should().Be(contactId);
        order.GetProperty(IsCancellationProperty).GetBoolean().Should().BeFalse();

        var stored = await ReadAsync(owner.OrganizationId, db => db.Orders.SingleAsync(row => row.Id == orderId, token));
        stored.OrderedAt.Should().Be(orderedAt.UtcDateTime);
        stored.ExternalRef.Should().Be("WEB-1");
        var lastOrderAt = await ReadAsync(owner.OrganizationId, db => db.Contacts
            .Where(contact => contact.Id == contactId)
            .Select(contact => contact.LastOrderAt)
            .SingleAsync(token));
        lastOrderAt.Should().Be(orderedAt.UtcDateTime);
        var activity = await ReadAsync(owner.OrganizationId, db => db.Activities
            .Where(row => row.ContactId == contactId && row.Type == ActivityTypes.OrderRecorded)
            .ToListAsync(token));
        activity.Should().ContainSingle();
        activity[0].ActorUserId.Should().BeNull();
        activity[0].OccurredAt.Should().Be(orderedAt.UtcDateTime);
        var outbox = await ReadAsync(owner.OrganizationId, db => db.Set<OutboxMessage>()
            .IgnoreQueryFilters()
            .Where(message => message.Type == typeof(OrderRecorded).FullName)
            .Select(message => message.Payload)
            .ToListAsync(token));
        outbox.Should().ContainSingle(payload => payload.Contains(orderId.ToString()));
        var config = await AuthTestClient.ReadJsonAsync(await admin.GetAsync(CrmRoutes.OrderWebhook, token), token);
        config.GetProperty(LastReceivedAtProperty).ValueKind.Should().NotBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task SignedWebhook_MatchesAContactByExternalRef_AndRecordsACancellation()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var secret = await ConfigureWebhookAsync(admin, token);
        var contactBody = ContactFaker.Create();
        var contactId = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, contactBody, token));
        await SetContactExternalRefAsync(owner.OrganizationId, contactId, "CRM-CONTACT-7", ContactSources.Manual, token);
        using var anonymous = AuthTestClient.CreateClient(_factory, CultureCodes.English);
        var firstOrderedAt = WholeSecond(_factory.Clock.GetUtcNow().AddHours(-3));

        var first = await SendSignedAsync(
            anonymous,
            owner.OrganizationId,
            secret,
            new
            {
                externalRef = "WEB-EXT-1",
                orderedAt = firstOrderedAt,
                totalAmount = 25m,
                contactExternalRef = "CRM-CONTACT-7",
            },
            token);
        first.StatusCode.Should().Be(HttpStatusCode.Created);

        var cancelOrderedAt = WholeSecond(_factory.Clock.GetUtcNow().AddHours(-1));
        var cancellation = await SendSignedAsync(
            anonymous,
            owner.OrganizationId,
            secret,
            new
            {
                externalRef = "WEB-EXT-1-CANCEL",
                orderedAt = cancelOrderedAt,
                totalAmount = -25m,
                isCancellation = true,
                contactEmail = contactBody.Email,
            },
            token);
        cancellation.StatusCode.Should().Be(HttpStatusCode.Created);
        var cancellationId = (await AuthTestClient.ReadJsonAsync(cancellation, token)).GetProperty(OrderIdProperty).GetGuid();
        var cancellationOrder = await AuthTestClient.ReadJsonAsync(
            await admin.GetAsync(IdentityApi.Route(CrmRoutes.OrderById, cancellationId), token),
            token);
        cancellationOrder.GetProperty(SourceProperty).GetString().Should().Be(OrderSources.Webhook);
        cancellationOrder.GetProperty(IsCancellationProperty).GetBoolean().Should().BeTrue();
        cancellationOrder.GetProperty(TotalAmountProperty).GetDecimal().Should().Be(-25m);
        cancellationOrder.GetProperty(CancelledOrderIdProperty).ValueKind.Should().Be(JsonValueKind.Null);
        var lastOrderAt = await ReadAsync(owner.OrganizationId, db => db.Contacts
            .Where(contact => contact.Id == contactId)
            .Select(contact => contact.LastOrderAt)
            .SingleAsync(token));
        lastOrderAt.Should().Be(firstOrderedAt.UtcDateTime, "a cancellation leaves the contact's last order instant unchanged");
    }

    [Fact]
    public async Task DuplicateReplay_ReturnsTheExistingOrderWithoutASecondWrite()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var secret = await ConfigureWebhookAsync(admin, token);
        var contactBody = ContactFaker.Create();
        var contactId = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, contactBody, token));
        using var anonymous = AuthTestClient.CreateClient(_factory, CultureCodes.English);
        var payload = new
        {
            externalRef = "WEB-REPLAY-1",
            orderedAt = _factory.Clock.GetUtcNow().AddHours(-1),
            totalAmount = 11m,
            contactEmail = contactBody.Email,
        };

        var first = await SendSignedAsync(anonymous, owner.OrganizationId, secret, payload, token);
        first.StatusCode.Should().Be(HttpStatusCode.Created);
        var firstReceipt = await AuthTestClient.ReadJsonAsync(first, token);
        var second = await SendSignedAsync(anonymous, owner.OrganizationId, secret, payload, token);

        second.StatusCode.Should().Be(HttpStatusCode.OK);
        var secondReceipt = await AuthTestClient.ReadJsonAsync(second, token);
        secondReceipt.GetProperty(OrderIdProperty).GetGuid().Should().Be(firstReceipt.GetProperty(OrderIdProperty).GetGuid());
        secondReceipt.GetProperty(DuplicateProperty).GetBoolean().Should().BeTrue();
        (await ReadAsync(owner.OrganizationId, db => db.Orders.CountAsync(row => row.ContactId == contactId, token))).Should().Be(1);
        (await ReadAsync(owner.OrganizationId, db => db.Activities.CountAsync(row => row.ContactId == contactId && row.Type == ActivityTypes.OrderRecorded, token))).Should().Be(1);
        (await ReadAsync(owner.OrganizationId, db => db.Set<OutboxMessage>()
            .IgnoreQueryFilters()
            .CountAsync(message => message.Type == typeof(OrderRecorded).FullName, token))).Should().Be(1);
    }

    [Fact]
    public async Task ParallelSignedDeliveries_WithDistinctExternalRefs_AllCreateOrders()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var secret = await ConfigureWebhookAsync(admin, token);
        var emails = new List<string>();
        for (var index = 0; index < ParallelDeliveryCount; index++)
        {
            var contactBody = ContactFaker.Create();
            await CrmApi.CreateContactAsync(admin, contactBody, token);
            emails.Add(contactBody.Email!);
        }

        using var anonymous = AuthTestClient.CreateClient(_factory, CultureCodes.English);
        var orderedAt = WholeSecond(_factory.Clock.GetUtcNow().AddHours(-1));
        var deliveries = emails
            .Select((email, index) => SendSignedAsync(
                anonymous,
                owner.OrganizationId,
                secret,
                new
                {
                    externalRef = $"WEB-PARALLEL-{index}",
                    orderedAt,
                    totalAmount = 10m,
                    contactEmail = email,
                },
                token))
            .ToList();

        var responses = await Task.WhenAll(deliveries);

        responses.Select(response => response.StatusCode).Should().OnlyContain(status => status == HttpStatusCode.Created);
        var count = await ReadAsync(owner.OrganizationId, db => db.Orders.CountAsync(row => row.Source == OrderSources.Webhook, token));
        count.Should().Be(ParallelDeliveryCount);
    }

    [Fact]
    public async Task OrderedAt_RequiresAnExplicitOffset()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var secret = await ConfigureWebhookAsync(admin, token);
        var contactBody = ContactFaker.Create();
        await CrmApi.CreateContactAsync(admin, contactBody, token);
        using var anonymous = AuthTestClient.CreateClient(_factory, CultureCodes.English);
        var instant = WholeSecond(_factory.Clock.GetUtcNow().AddHours(-1));
        var local = instant.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);

        var offsetLess = await SendSignedAsync(
            anonymous,
            owner.OrganizationId,
            secret,
            new { externalRef = "WEB-OFFSET-1", orderedAt = local, totalAmount = 10m, contactEmail = contactBody.Email },
            token);
        offsetLess.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CrmApi.ErrorCodeAsync(offsetLess, token)).Should().Be(CrmErrorCodes.OrderWebhookPayloadInvalid);

        var utc = await SendSignedAsync(
            anonymous,
            owner.OrganizationId,
            secret,
            new { externalRef = "WEB-OFFSET-2", orderedAt = $"{local}Z", totalAmount = 10m, contactEmail = contactBody.Email },
            token);
        utc.StatusCode.Should().Be(HttpStatusCode.Created);

        var offset = await SendSignedAsync(
            anonymous,
            owner.OrganizationId,
            secret,
            new { externalRef = "WEB-OFFSET-3", orderedAt = $"{local}+02:00", totalAmount = 10m, contactEmail = contactBody.Email },
            token);
        offset.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task EveryAuthenticationFailure_AnswersTheSameUnauthorizedCodeWithoutWrites()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var secret = await ConfigureWebhookAsync(admin, token);
        var contactBody = ContactFaker.Create();
        var contactId = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, contactBody, token));
        using var anonymous = AuthTestClient.CreateClient(_factory, CultureCodes.English);
        var now = _factory.Clock.GetUtcNow();
        var payload = new
        {
            externalRef = "WEB-AUTH-1",
            orderedAt = now.AddHours(-1),
            totalAmount = 10m,
            contactEmail = contactBody.Email,
        };

        var invalidSignature = await SendSignedAsync(anonymous, owner.OrganizationId, secret, payload, token, signatureSecret: "wrong-secret");
        await AssertUnauthorizedAsync(invalidSignature, token);

        var expiredTimestamp = now.AddMinutes(-10).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var expired = await SendSignedAsync(anonymous, owner.OrganizationId, secret, payload, token, timestampOverride: expiredTimestamp);
        await AssertUnauthorizedAsync(expired, token);

        (await admin.PutAsJsonAsync(CrmRoutes.OrderWebhook, new { enabled = false }, token)).StatusCode.Should().Be(HttpStatusCode.OK);
        var disabled = await SendSignedAsync(anonymous, owner.OrganizationId, secret, payload, token);
        await AssertUnauthorizedAsync(disabled, token);
        (await admin.PutAsJsonAsync(CrmRoutes.OrderWebhook, new { enabled = true }, token)).StatusCode.Should().Be(HttpStatusCode.OK);

        var unknownOrganization = await SendSignedAsync(anonymous, Guid.NewGuid(), secret, payload, token);
        await AssertUnauthorizedAsync(unknownOrganization, token);

        (await ReadAsync(owner.OrganizationId, db => db.Orders.CountAsync(row => row.ContactId == contactId, token))).Should().Be(0);
    }

    [Fact]
    public async Task InvalidPayloadAndContactLookupFailures_ReturnTheirStableCodes()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var secret = await ConfigureWebhookAsync(admin, token);
        var firstContact = ContactFaker.Create();
        var secondContact = ContactFaker.Create();
        var firstContactId = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, firstContact, token));
        var secondContactId = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, secondContact, token));
        await SetContactExternalRefAsync(owner.OrganizationId, firstContactId, SharedContactExternalRef, ContactSources.Manual, token);
        await SetContactExternalRefAsync(owner.OrganizationId, secondContactId, SharedContactExternalRef, ContactSources.CsvImport, token);
        using var anonymous = AuthTestClient.CreateClient(_factory, CultureCodes.English);
        var orderedAt = _factory.Clock.GetUtcNow().AddHours(-1);

        var noContact = await SendSignedAsync(
            anonymous,
            owner.OrganizationId,
            secret,
            new { externalRef = "WEB-VALID-1", orderedAt, totalAmount = 10m },
            token);
        noContact.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CrmApi.ErrorCodeAsync(noContact, token)).Should().Be(CrmErrorCodes.OrderWebhookContactRequired);

        var badScale = await SendSignedAsync(
            anonymous,
            owner.OrganizationId,
            secret,
            new { externalRef = "WEB-VALID-2", orderedAt, totalAmount = 10.123m, contactEmail = firstContact.Email },
            token);
        badScale.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CrmApi.ErrorCodeAsync(badScale, token)).Should().Be(CrmErrorCodes.OrderWebhookPayloadInvalid);

        var missing = await SendSignedAsync(
            anonymous,
            owner.OrganizationId,
            secret,
            new { externalRef = "WEB-VALID-3", orderedAt, totalAmount = 10m, contactExternalRef = MissingExternalRef },
            token);
        missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CrmApi.ErrorCodeAsync(missing, token)).Should().Be(CrmErrorCodes.OrderWebhookContactNotFound);

        var ambiguous = await SendSignedAsync(
            anonymous,
            owner.OrganizationId,
            secret,
            new { externalRef = "WEB-VALID-4", orderedAt, totalAmount = 10m, contactExternalRef = SharedContactExternalRef },
            token);
        ambiguous.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await CrmApi.ErrorCodeAsync(ambiguous, token)).Should().Be(CrmErrorCodes.OrderWebhookContactAmbiguous);
    }

    [Fact]
    public async Task LiveLoop_SignedWebhookOrderReachesCampaignResultsThroughOutboxAndAttributionRefresh()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var templateId = await CampaignSendHarness.CreateTemplateAsync(admin, token);
        var treatmentBody = new ContactBody("Treatment", "Buyer", $"treatment{EmailDomain}", null, null, "DE", null, null, null, null);
        var holdoutBody = new ContactBody("Holdout", "Buyer", $"holdout{EmailDomain}", null, null, "DE", null, null, null, null);
        var treatmentId = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, treatmentBody, token));
        var holdoutId = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, holdoutBody, token));
        var initialNow = _factory.Clock.GetUtcNow();
        var startedAt = initialNow.AddDays(-3).UtcDateTime;
        var campaignId = await SeedCompletedCampaignAsync(owner.OrganizationId, templateId, startedAt, treatmentId, holdoutId, token);
        await RunAttributionAsync(owner.OrganizationId, campaignId, token);
        var before = await AuthTestClient.ReadJsonAsync(
            await admin.GetAsync(IdentityApi.Route(CampaignsRoutes.CampaignResults, campaignId), token),
            token);
        var beforeLift = before.GetProperty("lift").GetDouble();

        var secret = await ConfigureWebhookAsync(admin, token);
        using var anonymous = AuthTestClient.CreateClient(_factory, CultureCodes.English);
        var orderedAt = initialNow.AddHours(-6);
        var response = await SendSignedAsync(
            anonymous,
            owner.OrganizationId,
            secret,
            new
            {
                externalRef = "WEB-LIVE-1",
                orderedAt,
                totalAmount = LiveOrderTotal,
                contactEmail = treatmentBody.Email,
            },
            token);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var orderId = (await AuthTestClient.ReadJsonAsync(response, token)).GetProperty(OrderIdProperty).GetGuid();

        await OutboxDelivery.DeliverDueAsync<CrmDbContext>(_factory.Services, token);
        _factory.Clock.Advance(AttributionRefreshAdvance);
        await RunAttributionRefreshSweepAsync(token);
        await RunAttributionRefreshAsync(owner.OrganizationId, campaignId, token);

        var after = await AuthTestClient.ReadJsonAsync(
            await admin.GetAsync(IdentityApi.Route(CampaignsRoutes.CampaignResults, campaignId), token),
            token);
        after.GetProperty("treatment").GetProperty("converted").GetInt64().Should().Be(1);
        after.GetProperty("holdout").GetProperty("converted").GetInt64().Should().Be(0);
        after.GetProperty("lift").GetDouble().Should().NotBe(beforeLift);
        (await ReadAsync(owner.OrganizationId, db => db.Activities.AnyAsync(row => row.Type == ActivityTypes.OrderRecorded && row.ContactId == treatmentId, token)))
            .Should().BeTrue();
        orderId.Should().NotBeEmpty();
    }

    private static DateTimeOffset WholeSecond(DateTimeOffset instant) =>
        new(instant.Year, instant.Month, instant.Day, instant.Hour, instant.Minute, instant.Second, TimeSpan.Zero);

    private async Task<string> ConfigureWebhookAsync(HttpClient admin, CancellationToken cancellationToken)
    {
        var response = await admin.PostAsync(CrmRoutes.OrderWebhookRotate, null, cancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await AuthTestClient.ReadJsonAsync(response, cancellationToken)).GetProperty(SigningSecretProperty).GetString()!;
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
        var bytes = Encoding.UTF8.GetBytes(json);
        var timestamp = timestampOverride
            ?? _factory.Clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var signature = OrderWebhookSignature.Compute(signatureSecret ?? secret, timestamp, bytes);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{OrderWebhookPathPrefix}{organizationId:D}")
        {
            Content = new ByteArrayContent(bytes),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.TryAddWithoutValidation(OrderWebhookHeaders.TimestampHeader, timestamp);
        request.Headers.TryAddWithoutValidation(OrderWebhookHeaders.SignatureHeader, signature);
        return await client.SendAsync(request, cancellationToken);
    }

    private static async Task AssertUnauthorizedAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await CrmApi.ErrorCodeAsync(response, cancellationToken)).Should().Be(CrmErrorCodes.OrderWebhookUnauthorized);
    }

    private async Task SetContactExternalRefAsync(
        Guid organizationId,
        Guid contactId,
        string externalRef,
        string source,
        CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        var tenant = scope.ServiceProvider.GetRequiredService<IMutableTenantContext>();
        var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
        tenant.Set(organizationId);
        try
        {
            var contact = await db.Contacts.SingleAsync(row => row.Id == contactId, cancellationToken);
            contact.ExternalRef = externalRef;
            contact.Source = source;
            await db.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            tenant.Clear();
        }
    }

    private async Task<Guid> SeedCompletedCampaignAsync(
        Guid organizationId,
        Guid templateId,
        DateTime startedAt,
        Guid treatmentContactId,
        Guid holdoutContactId,
        CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        var tenant = scope.ServiceProvider.GetRequiredService<IMutableTenantContext>();
        var db = scope.ServiceProvider.GetRequiredService<CampaignsDbContext>();
        tenant.Set(organizationId);
        try
        {
            var campaign = new Campaign
            {
                OrganizationId = organizationId,
                Name = $"Webhook campaign {Guid.CreateVersion7():N}",
                TemplateId = templateId,
                Status = CampaignStatuses.Completed,
                HoldoutShareBps = HoldoutShareBps,
                HoldoutSeed = "webhook-seed",
                TargetingMode = CampaignTargetingModes.All,
                ConversionRule = CampaignConversionRules.AnyOrder,
                AttributionWindowDays = AttributionWindowDays,
                StartedAt = startedAt,
                CompletedAt = startedAt.AddDays(1),
                Source = CampaignSources.User,
            };
            db.Campaigns.Add(campaign);
            db.Recipients.Add(new Recipient
            {
                OrganizationId = organizationId,
                CampaignId = campaign.Id,
                ContactId = treatmentContactId,
                Arm = HoldoutArms.Treatment,
                IsTargeted = true,
                Locale = Locale,
            });
            db.Recipients.Add(new Recipient
            {
                OrganizationId = organizationId,
                CampaignId = campaign.Id,
                ContactId = holdoutContactId,
                Arm = HoldoutArms.Holdout,
                IsTargeted = true,
                Locale = Locale,
            });
            await db.SaveChangesAsync(cancellationToken);
            return campaign.Id;
        }
        finally
        {
            tenant.Clear();
        }
    }

    private async Task RunAttributionAsync(Guid organizationId, Guid campaignId, CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<CampaignAttributionJob>().ExecuteAsync(organizationId, campaignId, cancellationToken);
    }

    private async Task RunAttributionRefreshSweepAsync(CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<CampaignAttributionRefreshSweepJob>().ExecuteAsync(null, cancellationToken);
    }

    private async Task RunAttributionRefreshAsync(Guid organizationId, Guid campaignId, CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<CampaignAttributionRefreshJob>().ExecuteAsync(organizationId, campaignId, cancellationToken);
    }

    private async Task<List<string>> ReadAuditActionsAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        return await db.AuditEvents
            .IgnoreQueryFilters()
            .Where(audit => audit.OrganizationId == organizationId && audit.TargetType == CrmAuditTargetTypes.OrderWebhook)
            .Select(audit => audit.Action)
            .ToListAsync(cancellationToken);
    }

    private async Task<T> ReadAsync<T>(Guid organizationId, Func<CrmDbContext, Task<T>> read)
    {
        using var scope = _factory.Services.CreateScope();
        var tenant = scope.ServiceProvider.GetRequiredService<IMutableTenantContext>();
        var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
        tenant.Set(organizationId);
        try
        {
            return await read(db);
        }
        finally
        {
            tenant.Clear();
        }
    }
}
