using System.Globalization;
using System.Net;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Parley.Campaigns.Domain.Attribution;
using Parley.Campaigns.Domain.Campaigns;
using Parley.Campaigns.Domain.Recipients;
using Parley.Campaigns.Persistence;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Contracts.Events;
using Parley.Crm.Domain.Activities;
using Parley.Crm.Domain.Imports;
using Parley.Crm.Domain.Orders;
using Parley.Crm.Imports;
using Parley.Crm.Persistence;
using Parley.Identity.Authorization.Seed;
using Parley.Identity.Contracts.Organizations;
using Parley.Insights.Domain.Refresh;
using Parley.Insights.Persistence;
using Parley.IntegrationTests.Campaigns.Send.Support;
using Parley.IntegrationTests.Crm.Support;
using Parley.IntegrationTests.Identity.Support;
using Parley.IntegrationTests.Infrastructure.Auth;
using Parley.IntegrationTests.Infrastructure.Fixtures;
using Parley.IntegrationTests.Infrastructure.Hosting;
using Parley.IntegrationTests.Outbox.Support;
using Parley.SharedKernel.Outbox.Messages;
using Parley.SharedKernel.Tenancy.Abstractions;
using Xunit;

namespace Parley.IntegrationTests.Crm.Imports;

/// <summary>
/// Order CSV imports: preview and background execution matching contacts by external reference
/// or email, organization currency stamping, last order instant, timeline activities and outbox
/// events feeding insights and campaign refresh requests, idempotent re-import, out-of-scope
/// contact rejection and downloadable errors.
/// </summary>
public sealed class OrderImportTests(PostgresFixture postgres, MailpitFixture mailpit) : IAsyncLifetime
{
    private const string Kind = CrmImportKinds.Orders;
    private const string CsvHeaders = "external_ref,ordered_at,total_amount,line_count,is_cancellation,contact_external_ref,contact_email";
    private const string Locale = "en";
    private const string HoldoutSeed = "order-import";
    private const int HoldoutShareBps = 1000;
    private const int ClosedWindowDaysAgo = 2;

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
    public async Task Import_MatchesContactsStampsCurrencyUpdatesLastOrderAtAndFeedsRefreshRequests()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var buyerId = await CreateContactAsync(admin, owner.OrganizationId, "buyer@example.test", "ext-buyer", null, token);
        var secondId = await CreateContactAsync(admin, owner.OrganizationId, "second@example.test", "ext-second", null, token);
        var templateId = await CampaignSendHarness.CreateTemplateAsync(admin, token);
        var campaignId = await SeedCompletedCampaignAsync(
            owner.OrganizationId,
            templateId,
            _factory.Clock.GetUtcNow().UtcDateTime.AddDays(-ClosedWindowDaysAgo),
            buyerId,
            token);

        var orderedAt1 = WholeSecond(_factory.Clock.GetUtcNow().AddHours(-3));
        var dateOnly = _factory.Clock.GetUtcNow().UtcDateTime.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var orderedAt3 = WholeSecond(_factory.Clock.GetUtcNow().AddHours(-1));
        var csv = string.Join(
            "\n",
            CsvHeaders,
            string.Join(",", "INV-1", orderedAt1.ToString("O", CultureInfo.InvariantCulture), "50.00", "2", "false", "ext-buyer", ""),
            string.Join(",", "INV-2", dateOnly, "25.50", "", "", "", "second@example.test"),
            string.Join(",", "INV-3", orderedAt3.ToString("O", CultureInfo.InvariantCulture), "-10.00", "1", "yes", "ext-buyer", ""));
        var body = CrmImportApi.Body(csv, OrderMapping());

        var previewResponse = await CrmImportApi.PreviewAsync(admin, Kind, body, token);
        previewResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var preview = await AuthTestClient.ReadJsonAsync(previewResponse, token);
        preview.GetProperty("kind").GetString().Should().Be(Kind);
        preview.GetProperty("totalRows").GetInt32().Should().Be(3);
        preview.GetProperty("createRows").GetInt32().Should().Be(3);
        preview.GetProperty("invalidRows").GetInt32().Should().Be(0);
        preview.GetProperty("sampleRows")[0].GetProperty("action").GetString().Should().Be(CrmImportRowActions.Create);

        var updatePreview = await CrmImportApi.PreviewAsync(admin, Kind, CrmImportApi.Body(csv, OrderMapping(), duplicateMode: "update"), token);
        updatePreview.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CrmApi.FieldErrorCodeAsync(updatePreview, "duplicateMode", token))
            .Should().Be(CrmErrorCodes.ImportDuplicateModeInvalid);

        var importId = await CrmImportApi.ImportIdOfAsync(
            await CrmImportApi.StartAsync(admin, Kind, null, body, token),
            token);
        var completed = await CrmImportApi.WaitForCompletedAsync(admin, Kind, importId, token);
        completed.GetProperty("createdRows").GetInt32().Should().Be(3);
        completed.GetProperty("failedRows").GetInt32().Should().Be(0);

        var currency = await ReadCurrencyAsync(owner.OrganizationId, token);
        currency.Should().NotBeNullOrWhiteSpace();
        var orders = await ReadAsync(owner.OrganizationId, db => db.Orders
            .Where(order => order.Source == OrderSources.CsvImport)
            .OrderBy(order => order.ExternalRef)
            .ToListAsync(token));
        orders.Should().HaveCount(3);
        orders.Should().OnlyContain(order => order.Currency == currency);
        orders.Should().OnlyContain(order => order.CancelledOrderId == null);
        var first = orders.Single(order => order.ExternalRef == "INV-1");
        first.ContactId.Should().Be(buyerId);
        first.TotalAmount.Should().Be(50.00m);
        first.LineCount.Should().Be(2);
        first.IsCancellation.Should().BeFalse();
        first.OrderedAt.Should().Be(orderedAt1.UtcDateTime);
        var second = orders.Single(order => order.ExternalRef == "INV-2");
        second.ContactId.Should().Be(secondId);
        second.TotalAmount.Should().Be(25.50m);
        second.LineCount.Should().Be(1);
        second.OrderedAt.Should().Be(DateTime.Parse(dateOnly, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal));
        var cancellation = orders.Single(order => order.ExternalRef == "INV-3");
        cancellation.ContactId.Should().Be(buyerId);
        cancellation.TotalAmount.Should().Be(-10.00m);
        cancellation.IsCancellation.Should().BeTrue();

        var contacts = await ReadAsync(owner.OrganizationId, db => db.Contacts
            .Where(contact => contact.Id == buyerId || contact.Id == secondId)
            .ToListAsync(token));
        contacts.Single(contact => contact.Id == buyerId).LastOrderAt.Should().Be(orderedAt1.UtcDateTime);
        contacts.Single(contact => contact.Id == secondId).LastOrderAt.Should().Be(
            DateTime.Parse(dateOnly, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal));

        var payloads = await ReadAsync(owner.OrganizationId, db => db.Activities
            .Where(activity => activity.Type == ActivityTypes.OrderRecorded)
            .Select(activity => activity.Payload)
            .ToListAsync(token));
        payloads.Should().HaveCount(3);
        payloads.Should().Contain(payload => payload.Contains("INV-1", StringComparison.Ordinal));
        var outboxPayloads = await ReadAsync(owner.OrganizationId, db => db.Set<OutboxMessage>()
            .IgnoreQueryFilters()
            .Where(message => message.Type == typeof(OrderRecorded).FullName)
            .Select(message => message.Payload)
            .ToListAsync(token));
        outboxPayloads.Should().HaveCount(3);
        outboxPayloads.Should().Contain(payload => payload.Contains(first.Id.ToString(), StringComparison.Ordinal));

        await OutboxDelivery.DeliverDueAsync<CrmDbContext>(_factory.Services, token);
        var refresh = await ReadInsightsRefreshAsync(owner.OrganizationId, token);
        refresh.ProcessedAt.Should().BeNull();
        var attribution = await ReadAttributionRefreshAsync(owner.OrganizationId, token);
        attribution.Should().ContainSingle(request => request.CampaignId == campaignId && request.ProcessedAt == null);
    }

    [Fact]
    public async Task Import_MultipleOrdersForOneContactInOneBatch_KeepsTheLatestLastOrderAt()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var buyerId = await CreateContactAsync(admin, owner.OrganizationId, "buyer@example.test", "ext-buyer", null, token);
        var newer = WholeSecond(_factory.Clock.GetUtcNow().AddHours(-1));
        var older = WholeSecond(_factory.Clock.GetUtcNow().AddHours(-3));
        var csv = string.Join(
            "\n",
            CsvHeaders,
            string.Join(",", "INV-NEW", newer.ToString("O", CultureInfo.InvariantCulture), "50.00", "1", "false", "ext-buyer", ""),
            string.Join(",", "INV-OLD", older.ToString("O", CultureInfo.InvariantCulture), "30.00", "1", "false", "ext-buyer", ""));
        var body = CrmImportApi.Body(csv, OrderMapping());

        var importId = await CrmImportApi.ImportIdOfAsync(
            await CrmImportApi.StartAsync(admin, Kind, null, body, token),
            token);
        var completed = await CrmImportApi.WaitForCompletedAsync(admin, Kind, importId, token);

        completed.GetProperty("createdRows").GetInt32().Should().Be(2);
        completed.GetProperty("failedRows").GetInt32().Should().Be(0);
        var contact = await ReadAsync(owner.OrganizationId, db => db.Contacts
            .SingleAsync(row => row.Id == buyerId, token));
        contact.LastOrderAt.Should().Be(newer.UtcDateTime);
    }

    [Fact]
    public async Task Reimport_SkipsExistingOrders_AndCompletedJobReturnsEarly()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        await CreateContactAsync(admin, owner.OrganizationId, "buyer@example.test", "ext-buyer", null, token);
        var orderedAt = WholeSecond(_factory.Clock.GetUtcNow().AddHours(-1));
        var csv = string.Join(
            "\n",
            CsvHeaders,
            string.Join(",", "INV-1", orderedAt.ToString("O", CultureInfo.InvariantCulture), "10.00", "1", "false", "ext-buyer", ""));
        var body = CrmImportApi.Body(csv, OrderMapping());

        var firstId = await CrmImportApi.ImportIdOfAsync(
            await CrmImportApi.StartAsync(admin, Kind, null, body, token),
            token);
        (await CrmImportApi.WaitForCompletedAsync(admin, Kind, firstId, token))
            .GetProperty("createdRows").GetInt32().Should().Be(1);

        var secondPreview = await AuthTestClient.ReadJsonAsync(
            await CrmImportApi.PreviewAsync(admin, Kind, body, token),
            token);
        secondPreview.GetProperty("duplicateRows").GetInt32().Should().Be(1);
        secondPreview.GetProperty("createRows").GetInt32().Should().Be(0);

        var secondId = await CrmImportApi.ImportIdOfAsync(
            await CrmImportApi.StartAsync(admin, Kind, null, body, token),
            token);
        var secondCompleted = await CrmImportApi.WaitForCompletedAsync(admin, Kind, secondId, token);
        secondCompleted.GetProperty("skippedRows").GetInt32().Should().Be(1);
        secondCompleted.GetProperty("createdRows").GetInt32().Should().Be(0);
        secondCompleted.GetProperty("failedRows").GetInt32().Should().Be(0);

        using (var scope = _factory.Services.CreateScope())
        {
            var job = ActivatorUtilities.CreateInstance<CrmImportJob>(scope.ServiceProvider);
            await job.ExecuteAsync(owner.OrganizationId, firstId, token);
        }

        var orderCount = await ReadAsync(owner.OrganizationId, db => db.Orders
            .CountAsync(order => order.Source == OrderSources.CsvImport, token));
        orderCount.Should().Be(1);
        var activityCount = await ReadAsync(owner.OrganizationId, db => db.Activities
            .CountAsync(activity => activity.Type == ActivityTypes.OrderRecorded, token));
        activityCount.Should().Be(1);
        var outboxCount = await ReadAsync(owner.OrganizationId, db => db.Set<OutboxMessage>()
            .IgnoreQueryFilters()
            .CountAsync(message => message.Type == typeof(OrderRecorded).FullName, token));
        outboxCount.Should().Be(1);
    }

    [Fact]
    public async Task OutOfScopeContact_IsReportedAsNotFound_AndInvalidRowsAreDownloadable()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var repA = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.SalesRepRoleId, token);
        var repB = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.SalesRepRoleId, token);
        await CreateContactAsync(admin, owner.OrganizationId, "secret@example.test", "ext-secret", repB.UserId, token);
        using var repAClient = CrmApi.Client(_factory, repA.AccessToken);
        await CrmApi.CreateContactAsync(repAClient, ContactFaker.Create() with { Email = "repa@example.test" }, token);
        var first = WholeSecond(_factory.Clock.GetUtcNow().AddHours(-1));
        var second = WholeSecond(_factory.Clock.GetUtcNow().AddHours(-2));
        var third = WholeSecond(_factory.Clock.GetUtcNow().AddHours(-3));
        var csv = string.Join(
            "\n",
            CsvHeaders,
            string.Join(",", "INV-1", first.ToString("O", CultureInfo.InvariantCulture), "10.00", "1", "false", "ext-secret", ""),
            string.Join(",", "INV-2", second.ToString("O", CultureInfo.InvariantCulture), "20.00", "1", "false", "ext-missing", ""),
            string.Join(",", "INV-3", third.ToString("O", CultureInfo.InvariantCulture), "abc", "1", "false", "", "repa@example.test"));
        var body = CrmImportApi.Body(csv, OrderMapping());

        var preview = await AuthTestClient.ReadJsonAsync(
            await CrmImportApi.PreviewAsync(repAClient, Kind, body, token),
            token);
        preview.GetProperty("totalRows").GetInt32().Should().Be(3);
        preview.GetProperty("invalidRows").GetInt32().Should().Be(3);
        preview.GetProperty("createRows").GetInt32().Should().Be(0);
        preview.GetProperty("errors").EnumerateArray().Should().Contain(error =>
            error.GetProperty("rowNumber").GetInt32() == 2
            && error.GetProperty("field").GetString() == "contact_external_ref"
            && error.GetProperty("errorCode").GetString() == CrmErrorCodes.ImportContactNotFound);
        preview.GetProperty("errors").EnumerateArray().Should().Contain(error =>
            error.GetProperty("rowNumber").GetInt32() == 3
            && error.GetProperty("errorCode").GetString() == CrmErrorCodes.ImportContactNotFound);
        preview.GetProperty("errors").EnumerateArray().Should().Contain(error =>
            error.GetProperty("rowNumber").GetInt32() == 4
            && error.GetProperty("field").GetString() == "total_amount"
            && error.GetProperty("errorCode").GetString() == CrmErrorCodes.ImportAmountInvalid);

        var importId = await CrmImportApi.ImportIdOfAsync(
            await CrmImportApi.StartAsync(repAClient, Kind, null, body, token),
            token);
        var completed = await CrmImportApi.WaitForCompletedAsync(repAClient, Kind, importId, token);
        completed.GetProperty("failedRows").GetInt32().Should().Be(3);
        completed.GetProperty("createdRows").GetInt32().Should().Be(0);
        completed.GetProperty("hasErrorReport").GetBoolean().Should().BeTrue();
        var orders = await ReadAsync(owner.OrganizationId, db => db.Orders
            .CountAsync(order => order.Source == OrderSources.CsvImport, token));
        orders.Should().Be(0);

        var download = await CrmImportApi.DownloadErrorsAsync(repAClient, Kind, importId, token);
        download.StatusCode.Should().Be(HttpStatusCode.OK);
        var report = await download.Content.ReadAsStringAsync(token);
        report.Should().Contain(CrmErrorCodes.ImportContactNotFound);
        report.Should().Contain(CrmErrorCodes.ImportAmountInvalid);
        report.Should().NotContain("secret@example.test");
    }

    private static Dictionary<string, string> OrderMapping() => new()
    {
        ["external_ref"] = "external_ref",
        ["ordered_at"] = "ordered_at",
        ["total_amount"] = "total_amount",
        ["line_count"] = "line_count",
        ["is_cancellation"] = "is_cancellation",
        ["contact_external_ref"] = "contact_external_ref",
        ["contact_email"] = "contact_email",
    };

    private static DateTimeOffset WholeSecond(DateTimeOffset instant) =>
        new(instant.Year, instant.Month, instant.Day, instant.Hour, instant.Minute, instant.Second, TimeSpan.Zero);

    private async Task<Guid> CreateContactAsync(
        HttpClient admin,
        Guid organizationId,
        string email,
        string externalRef,
        Guid? ownerUserId,
        CancellationToken cancellationToken)
    {
        var body = ContactFaker.Create() with { Email = email, OwnerUserId = ownerUserId };
        var contactId = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, body, cancellationToken));
        using var scope = _factory.Services.CreateScope();
        var tenant = scope.ServiceProvider.GetRequiredService<IMutableTenantContext>();
        var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
        tenant.Set(organizationId);
        try
        {
            await db.Contacts
                .Where(contact => contact.Id == contactId)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(contact => contact.ExternalRef, externalRef),
                    cancellationToken);
        }
        finally
        {
            tenant.Clear();
        }

        return contactId;
    }

    private async Task<Guid> SeedCompletedCampaignAsync(
        Guid organizationId,
        Guid templateId,
        DateTime startedAt,
        Guid targetedContactId,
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
                Name = $"Campaign {Guid.CreateVersion7():N}",
                TemplateId = templateId,
                Status = CampaignStatuses.Completed,
                HoldoutShareBps = HoldoutShareBps,
                StartedAt = startedAt,
                CompletedAt = startedAt.AddDays(1),
                HoldoutSeed = HoldoutSeed,
                TargetingMode = CampaignTargetingModes.All,
                ConversionRule = CampaignConversionRules.AnyOrder,
                Source = CampaignSources.User,
            };
            db.Campaigns.Add(campaign);
            db.Recipients.Add(new Recipient
            {
                OrganizationId = organizationId,
                CampaignId = campaign.Id,
                ContactId = targetedContactId,
                Arm = HoldoutArms.Treatment,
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

    private async Task<string> ReadCurrencyAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        var tenant = scope.ServiceProvider.GetRequiredService<IMutableTenantContext>();
        var reader = scope.ServiceProvider.GetRequiredService<IOrganizationCurrencyReader>();
        tenant.Set(organizationId);
        try
        {
            return await reader.ReadAsync(cancellationToken) ?? string.Empty;
        }
        finally
        {
            tenant.Clear();
        }
    }

    private async Task<DataRefreshRequest> ReadInsightsRefreshAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        var tenant = scope.ServiceProvider.GetRequiredService<IMutableTenantContext>();
        var db = scope.ServiceProvider.GetRequiredService<InsightsDbContext>();
        tenant.Set(organizationId);
        try
        {
            return await db.DataRefreshRequests.SingleAsync(request => request.OrganizationId == organizationId, cancellationToken);
        }
        finally
        {
            tenant.Clear();
        }
    }

    private async Task<List<AttributionRefreshRequest>> ReadAttributionRefreshAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        var tenant = scope.ServiceProvider.GetRequiredService<IMutableTenantContext>();
        var db = scope.ServiceProvider.GetRequiredService<CampaignsDbContext>();
        tenant.Set(organizationId);
        try
        {
            return await db.AttributionRefreshRequests.ToListAsync(cancellationToken);
        }
        finally
        {
            tenant.Clear();
        }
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
