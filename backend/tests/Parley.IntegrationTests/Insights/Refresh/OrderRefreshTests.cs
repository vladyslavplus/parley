using System.Net;
using AwesomeAssertions;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Parley.Crm.Persistence;
using Parley.Identity.Contracts.Organizations;
using Parley.Insights.Domain.Daily;
using Parley.Insights.Domain.Refresh;
using Parley.Insights.Domain.Rfm;
using Parley.Insights.Features.Daily;
using Parley.Insights.Features.Refresh;
using Parley.Insights.Persistence;
using Parley.IntegrationTests.Crm.Support;
using Parley.IntegrationTests.Identity.Support;
using Parley.IntegrationTests.Infrastructure.Fixtures;
using Parley.IntegrationTests.Infrastructure.Hosting;
using Parley.IntegrationTests.Outbox.Support;
using Parley.SharedKernel.Tenancy.Abstractions;
using Xunit;

namespace Parley.IntegrationTests.Insights.Refresh;

/// <summary>
/// A recorded order asks Insights for a refresh of the organization. The five-minute sweep queues the refresh once the debounce
/// has passed. The refresh recomputes today's RFM snapshot and priority list under the day lock, stamps the request processed,
/// and returns at once for a request that is already processed.
/// </summary>
public sealed class OrderRefreshTests(PostgresFixture postgres, MailpitFixture mailpit) : IAsyncLifetime
{
    private const decimal RecordedTotal = 75m;
    private const int OneOrder = 1;
    private static readonly TimeSpan PastDebounce = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan OneMinute = TimeSpan.FromMinutes(1);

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
    public async Task RecordedOrder_IsQueuedAfterTheDebounce_AndTheRefreshStampsTodayOnceAndSkipsAProcessedRequest()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var contactId = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactFaker.Create(), token));
        var asOf = await TodayAsync(owner.OrganizationId, token);

        (await OrderApi.RecordAsync(admin, contactId, _factory.Clock.GetUtcNow().AddHours(-1), RecordedTotal, token))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        await OutboxDelivery.DeliverDueAsync<CrmDbContext>(_factory.Services, token);
        var requested = await ReadRequestAsync(owner.OrganizationId, token);
        requested.ProcessedAt.Should().BeNull();

        await RunSweepAsync(token);
        _jobs.Created.Should().NotContain(job => job.Type == typeof(InsightsDataRefreshJob), "the debounce has not passed yet");

        _factory.Clock.Advance(PastDebounce);
        await RunSweepAsync(token);
        _jobs.Created.Should().ContainSingle(job =>
            job.Type == typeof(InsightsDataRefreshJob) && job.Args.Contains(owner.OrganizationId));

        await RunRefreshAsync(owner.OrganizationId, token);
        (await ReadRequestAsync(owner.OrganizationId, token)).ProcessedAt.Should().Be(requested.RequestedAt);
        var computed = await ReadDailyRunAsync(owner.OrganizationId, asOf, token);
        computed.RfmCompletedAt.Should().NotBeNull();
        computed.PriorityCompletedAt.Should().NotBeNull();

        _factory.Clock.Advance(OneMinute);
        await RunRefreshAsync(owner.OrganizationId, token);
        (await ReadDailyRunAsync(owner.OrganizationId, asOf, token)).RfmCompletedAt.Should().Be(computed.RfmCompletedAt);
    }

    [Fact]
    public async Task Refresh_WhenTodaysRfmIsAlreadyStamped_RecomputesRfmWithTheOrder_AndStampsPriority()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var contactId = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactFaker.Create(), token));
        var asOf = await TodayAsync(owner.OrganizationId, token);
        await StampRfmCompletedAsync(owner.OrganizationId, asOf, token);

        (await OrderApi.RecordAsync(admin, contactId, _factory.Clock.GetUtcNow().AddHours(-1), RecordedTotal, token))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        await OutboxDelivery.DeliverDueAsync<CrmDbContext>(_factory.Services, token);
        var requested = await ReadRequestAsync(owner.OrganizationId, token);

        _factory.Clock.Advance(PastDebounce);
        await RunSweepAsync(token);
        await RunRefreshAsync(owner.OrganizationId, token);

        (await ReadRequestAsync(owner.OrganizationId, token)).ProcessedAt.Should().Be(requested.RequestedAt);
        var snapshot = await ReadRfmRowAsync(owner.OrganizationId, contactId, asOf, token);
        snapshot.Frequency.Should().Be(OneOrder);
        snapshot.Monetary.Should().Be(RecordedTotal);
        (await ReadDailyRunAsync(owner.OrganizationId, asOf, token)).PriorityCompletedAt.Should().NotBeNull();
    }

    private async Task<DateOnly> TodayAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        var organizations = scope.ServiceProvider.GetRequiredService<IOrganizationDirectory>();
        return await OrganizationDays.TodayAsync(organizations, _factory.Clock, organizationId, cancellationToken);
    }

    /// <summary>Stamps today's RFM step complete, as the daily run does before its priority step.</summary>
    private async Task StampRfmCompletedAsync(Guid organizationId, DateOnly asOf, CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        var tenant = scope.ServiceProvider.GetRequiredService<IMutableTenantContext>();
        var db = scope.ServiceProvider.GetRequiredService<InsightsDbContext>();
        tenant.Set(organizationId);
        try
        {
            await DailyRunStamps.MarkRfmCompletedAsync(db, organizationId, asOf, _factory.Clock.GetUtcNow().UtcDateTime, cancellationToken);
        }
        finally
        {
            tenant.Clear();
        }
    }

    private async Task RunSweepAsync(CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        var sweep = scope.ServiceProvider.GetRequiredService<InsightsDataRefreshSweepJob>();
        await sweep.ExecuteAsync(null, cancellationToken);
    }

    private async Task RunRefreshAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        var job = scope.ServiceProvider.GetRequiredService<InsightsDataRefreshJob>();
        await job.ExecuteAsync(organizationId, cancellationToken);
    }

    private async Task<DataRefreshRequest> ReadRequestAsync(Guid organizationId, CancellationToken cancellationToken)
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

    private async Task<DailyRun> ReadDailyRunAsync(Guid organizationId, DateOnly asOf, CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        var tenant = scope.ServiceProvider.GetRequiredService<IMutableTenantContext>();
        var db = scope.ServiceProvider.GetRequiredService<InsightsDbContext>();
        tenant.Set(organizationId);
        try
        {
            return await db.DailyRuns.SingleAsync(run => run.AsOf == asOf, cancellationToken);
        }
        finally
        {
            tenant.Clear();
        }
    }

    private async Task<RfmSnapshot> ReadRfmRowAsync(Guid organizationId, Guid contactId, DateOnly asOf, CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        var tenant = scope.ServiceProvider.GetRequiredService<IMutableTenantContext>();
        var db = scope.ServiceProvider.GetRequiredService<InsightsDbContext>();
        tenant.Set(organizationId);
        try
        {
            return await db.RfmSnapshots.SingleAsync(row => row.ContactId == contactId && row.AsOf == asOf, cancellationToken);
        }
        finally
        {
            tenant.Clear();
        }
    }
}
