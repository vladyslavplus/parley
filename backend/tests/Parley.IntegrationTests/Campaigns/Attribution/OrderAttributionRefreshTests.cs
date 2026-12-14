using System.Net;
using AwesomeAssertions;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Parley.Campaigns.Domain.Attribution;
using Parley.Campaigns.Domain.Campaigns;
using Parley.Campaigns.Domain.Recipients;
using Parley.Campaigns.Features.Campaigns.Attribution.Refresh;
using Parley.Campaigns.Persistence;
using Parley.Crm.Persistence;
using Parley.IntegrationTests.Campaigns.Send.Support;
using Parley.IntegrationTests.Crm.Support;
using Parley.IntegrationTests.Identity.Support;
using Parley.IntegrationTests.Infrastructure.Auth;
using Parley.IntegrationTests.Infrastructure.Fixtures;
using Parley.IntegrationTests.Infrastructure.Hosting;
using Parley.IntegrationTests.Outbox.Support;
using Parley.SharedKernel.Tenancy.Abstractions;
using Xunit;

namespace Parley.IntegrationTests.Campaigns.Attribution;

/// <summary>
/// An order or a cancellation asks attribution to rerun the completed campaigns that targeted the contact and whose window
/// contains the event instant. A campaign with final figures gets no request. The sweep only enqueues the refresh job, and the
/// job stamps the request processed after its run.
/// </summary>
public sealed class OrderAttributionRefreshTests(PostgresFixture postgres, MailpitFixture mailpit) : IAsyncLifetime
{
    private const decimal OrderTotal = 42m;
    private const int InWindowDaysAgo = 2;
    private const int ClosedWindowDaysAgo = 60;
    private const int WindowDays = 14;
    private const int HoldoutShare = 1000;
    private const string Locale = "en";
    private const string SeedValue = "order-refresh";
    private static readonly TimeSpan PastDebounce = TimeSpan.FromMinutes(3);

    private IdentityApiFactory _factory = null!;
    private RecordingBackgroundJobClient _jobs = null!;

    public async ValueTask InitializeAsync()
    {
        await postgres.ResetDataAsync(TestContext.Current.CancellationToken);
        _factory = new IdentityApiFactory(
            postgres,
            mailpit,
            extraServices: services =>
            {
                services.RemoveAll<IBackgroundJobClient>();
                services.AddSingleton<IBackgroundJobClient>(provider =>
                {
                    _jobs = new RecordingBackgroundJobClient(new BackgroundJobClient(provider.GetRequiredService<JobStorage>()));
                    return _jobs;
                });
            });
    }

    public ValueTask DisposeAsync()
    {
        _factory.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Order_RequestsOnlyTheCompletedCampaignWhoseWindowContainsIt()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var templateId = await CampaignSendHarness.CreateTemplateAsync(admin, token);
        var buyerId = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactFaker.Create(), token));
        var otherId = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactFaker.Create(), token));
        var now = _factory.Clock.GetUtcNow().UtcDateTime;

        var inWindow = await SeedCampaignAsync(owner.OrganizationId, templateId, now.AddDays(-InWindowDaysAgo), buyerId, token);
        await SeedCampaignAsync(owner.OrganizationId, templateId, now.AddDays(-ClosedWindowDaysAgo), buyerId, token);
        await SeedCampaignAsync(owner.OrganizationId, templateId, now.AddDays(-InWindowDaysAgo), otherId, token);

        (await OrderApi.RecordAsync(admin, buyerId, _factory.Clock.GetUtcNow().AddHours(-1), OrderTotal, token))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        await OutboxDelivery.DeliverDueAsync<CrmDbContext>(_factory.Services, token);

        var requested = await ReadRequestsAsync(owner.OrganizationId, token);
        requested.Should().ContainSingle(request => request.CampaignId == inWindow && request.ProcessedAt == null);

        _factory.Clock.Advance(PastDebounce);
        await RunSweepAsync(token);

        _jobs.Created.Should().ContainSingle(job =>
            job.Type == typeof(CampaignAttributionRefreshJob) && job.Args.Contains(owner.OrganizationId) && job.Args.Contains(inWindow));
        (await ReadRequestsAsync(owner.OrganizationId, token))
            .Should().ContainSingle(request => request.CampaignId == inWindow && request.ProcessedAt == null, "the sweep only enqueues");

        await RunRefreshAsync(owner.OrganizationId, inWindow, token);
        (await ReadRequestsAsync(owner.OrganizationId, token))
            .Should().ContainSingle(request => request.CampaignId == inWindow && request.ProcessedAt == requested.Single().RequestedAt);
    }

    [Fact]
    public async Task Cancellation_RequestsTheCampaignWhoseWindowContainsTheCancelTime()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var templateId = await CampaignSendHarness.CreateTemplateAsync(admin, token);
        var buyerId = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactFaker.Create(), token));
        var now = _factory.Clock.GetUtcNow().UtcDateTime;
        var campaignId = await SeedCampaignAsync(owner.OrganizationId, templateId, now.AddDays(-InWindowDaysAgo), buyerId, token);

        // The order is dated before the campaign started, so recording it requests nothing.
        var orderId = CrmApi.IdOf(await AuthTestClient.ReadJsonAsync(
            await OrderApi.RecordAsync(admin, buyerId, now.AddDays(-InWindowDaysAgo - 1), OrderTotal, token), token));
        await OutboxDelivery.DeliverDueAsync<CrmDbContext>(_factory.Services, token);
        (await ReadRequestsAsync(owner.OrganizationId, token)).Should().BeEmpty();

        (await OrderApi.CancelAsync(admin, orderId, token)).StatusCode.Should().Be(HttpStatusCode.Created);
        await OutboxDelivery.DeliverDueAsync<CrmDbContext>(_factory.Services, token);

        (await ReadRequestsAsync(owner.OrganizationId, token))
            .Should().ContainSingle(request => request.CampaignId == campaignId && request.ProcessedAt == null);
    }

    [Fact]
    public async Task Order_DoesNotRequestACampaignWhoseFiguresAreAlreadyFinal()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var templateId = await CampaignSendHarness.CreateTemplateAsync(admin, token);
        var buyerId = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactFaker.Create(), token));
        var now = _factory.Clock.GetUtcNow().UtcDateTime;
        var startedAt = now.AddDays(-WindowDays - 6);
        var finalCampaign = await SeedCampaignAsync(owner.OrganizationId, templateId, startedAt, buyerId, token);
        var openCampaign = await SeedCampaignAsync(owner.OrganizationId, templateId, startedAt, buyerId, token);
        var windowEndsAt = startedAt.AddDays(WindowDays);
        await SeedResultAsync(owner.OrganizationId, finalCampaign, windowEndsAt, windowEndsAt.AddDays(1), token);

        // Dated inside both windows, after the final run: only the campaign without final figures is requested.
        (await OrderApi.RecordAsync(admin, buyerId, now.AddDays(-WindowDays + 2), OrderTotal, token))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        await OutboxDelivery.DeliverDueAsync<CrmDbContext>(_factory.Services, token);

        var requests = await ReadRequestsAsync(owner.OrganizationId, token);
        requests.Should().ContainSingle(request => request.CampaignId == openCampaign);
        requests.Should().NotContain(request => request.CampaignId == finalCampaign);
    }

    /// <summary>Inserts a completed campaign with one targeted recipient, in the state the send pipeline leaves it.</summary>
    private async Task<Guid> SeedCampaignAsync(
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
                HoldoutShareBps = HoldoutShare,
                StartedAt = startedAt,
                CompletedAt = startedAt.AddDays(1),
                HoldoutSeed = SeedValue,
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

    /// <summary>Stores a campaign result computed at <paramref name="computedAt"/> for a window ending at <paramref name="windowEndsAt"/>.</summary>
    private async Task SeedResultAsync(
        Guid organizationId,
        Guid campaignId,
        DateTime windowEndsAt,
        DateTime computedAt,
        CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        var tenant = scope.ServiceProvider.GetRequiredService<IMutableTenantContext>();
        var db = scope.ServiceProvider.GetRequiredService<CampaignsDbContext>();
        tenant.Set(organizationId);
        try
        {
            db.CampaignResults.Add(new CampaignResult
            {
                OrganizationId = organizationId,
                CampaignId = campaignId,
                WindowEndsAt = windowEndsAt,
                ComputedAt = computedAt,
            });
            await db.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            tenant.Clear();
        }
    }

    private async Task RunSweepAsync(CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        var sweep = scope.ServiceProvider.GetRequiredService<CampaignAttributionRefreshSweepJob>();
        await sweep.ExecuteAsync(null, cancellationToken);
    }

    private async Task RunRefreshAsync(Guid organizationId, Guid campaignId, CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        var job = scope.ServiceProvider.GetRequiredService<CampaignAttributionRefreshJob>();
        await job.ExecuteAsync(organizationId, campaignId, cancellationToken);
    }

    private async Task<List<AttributionRefreshRequest>> ReadRequestsAsync(Guid organizationId, CancellationToken cancellationToken)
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
}
