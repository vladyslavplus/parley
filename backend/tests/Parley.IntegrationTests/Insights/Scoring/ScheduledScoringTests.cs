using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Parley.Api.Controllers.Insights;
using Parley.Crm.Persistence;
using Parley.Identity.Authorization.Seed;
using Parley.Insights.Contracts.Scores;
using Parley.Insights.Domain.Ml;
using Parley.Insights.Features.Scoring.Client;
using Parley.Insights.Features.Scoring.Models;
using Parley.Insights.Features.Scoring.Run;
using Parley.Insights.Features.Scoring.Schedule;
using Parley.Insights.Persistence;
using Parley.IntegrationTests.Crm.Support;
using Parley.IntegrationTests.Identity.Support;
using Parley.IntegrationTests.Infrastructure.Auth;
using Parley.IntegrationTests.Infrastructure.Fixtures;
using Parley.IntegrationTests.Infrastructure.Hosting;
using Parley.IntegrationTests.Insights.Scoring.Support;
using Parley.IntegrationTests.Outbox.Support;
using Parley.SharedKernel.Tenancy.Abstractions;
using Xunit;

namespace Parley.IntegrationTests.Insights.Scoring;

/// <summary>
/// Freshness status and scheduled scoring sweep: status moves from never scored to fresh and to stale after an order
/// change, while the sweep respects the ML switch, order debounce, run cooldown, active runs and the local daily hour.
/// </summary>
public sealed class ScheduledScoringTests(PostgresFixture postgres, MailpitFixture mailpit) : IAsyncLifetime
{
    private const string ApiKey = "test-key";
    private const string ApiKeyConfigurationKey = "Insights:Scoring:ApiKey";
    private const string DailyHourConfigurationKey = "Insights:Scoring:Schedule:DailyRunLocalHour";
    private const string DailyHour = "3";
    private const string UpliftKind = ScoreKinds.Uplift;
    private const decimal OrderTotal = 100m;
    private const string FreshnessProperty = "freshness";
    private const string EffectiveModelVersionProperty = "effectiveModelVersion";
    private const string LastCompletedAtProperty = "lastCompletedAt";
    private const string LastCompletedModelVersionProperty = "lastCompletedModelVersion";
    private const string LastRunStatusProperty = "lastRunStatus";
    private const string LastRunIdProperty = "lastRunId";
    private const string ActiveRunIdProperty = "activeRunId";
    private const string ContactsScoredProperty = "contactsScored";
    private const string OrdersChangedSinceLastRunProperty = "ordersChangedSinceLastRun";
    private const string OrdersChangedAtProperty = "ordersChangedAt";
    private const string MlEnabledProperty = "mlEnabled";
    private const string ScheduleEnabledProperty = "scheduleEnabled";
    private const string DailyRunLocalHourProperty = "dailyRunLocalHour";
    private const string UpliftProperty = "uplift";
    private const string ClvProperty = "clv";
    private const string IdProperty = "id";

    private readonly FakeScoringService _scoring = new();

    private IdentityApiFactory _factory = null!;
    private RecordingBackgroundJobClient _jobs = null!;

    public async ValueTask InitializeAsync()
    {
        await postgres.ResetDataAsync(TestContext.Current.CancellationToken);
        _factory = new IdentityApiFactory(
            postgres,
            mailpit,
            extraConfiguration: new Dictionary<string, string?>
            {
                [ApiKeyConfigurationKey] = ApiKey,
                [DailyHourConfigurationKey] = DailyHour,
            },
            extraServices: services =>
            {
                services.RemoveAll<IBackgroundJobClient>();
                services.AddSingleton<IBackgroundJobClient>(provider =>
                {
                    _jobs = new RecordingBackgroundJobClient(new BackgroundJobClient(provider.GetRequiredService<JobStorage>()));
                    return _jobs;
                });
                services.AddHttpClient<ScoringServiceClient>()
                    .ConfigurePrimaryHttpMessageHandler(() => _scoring);
            });
    }

    public ValueTask DisposeAsync()
    {
        _factory.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task ScoringStatus_ReportsNeverScoredThenFreshThenStaleAfterAnOrderArrives()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        await EnableMlAsync(admin, token);
        await SyncModelsAsync(token);
        var contactId = await CreateOrderedContactAsync(admin, token);
        await OutboxDelivery.DeliverDueAsync<CrmDbContext>(_factory.Services, token);

        var initial = await GetStatusAsync(admin, token);
        initial.GetProperty(MlEnabledProperty).GetBoolean().Should().BeTrue();
        initial.GetProperty(ScheduleEnabledProperty).GetBoolean().Should().BeTrue();
        initial.GetProperty(DailyRunLocalHourProperty).GetInt32().Should().Be(3);
        initial.GetProperty(OrdersChangedAtProperty).ValueKind.Should().NotBe(JsonValueKind.Null);
        var initialUplift = initial.GetProperty(UpliftProperty);
        initialUplift.GetProperty(FreshnessProperty).GetString().Should().Be(ScoringFreshnessStatuses.NeverScored);
        initialUplift.GetProperty(EffectiveModelVersionProperty).GetString().Should().Be(FakeScoringService.ModelVersion);
        initialUplift.GetProperty(OrdersChangedSinceLastRunProperty).GetBoolean().Should().BeTrue();
        initial.GetProperty(ClvProperty).GetProperty(FreshnessProperty).GetString().Should().Be(ScoringFreshnessStatuses.NoModel);

        var runId = await StartRunAsync(admin, UpliftKind, token);
        await RunScoringJobAsync(owner.OrganizationId, runId, token);

        var fresh = await GetStatusAsync(admin, token);
        var freshUplift = fresh.GetProperty(UpliftProperty);
        freshUplift.GetProperty(FreshnessProperty).GetString().Should().Be(ScoringFreshnessStatuses.Fresh);
        freshUplift.GetProperty(LastCompletedAtProperty).ValueKind.Should().NotBe(JsonValueKind.Null);
        freshUplift.GetProperty(LastCompletedModelVersionProperty).GetString().Should().Be(FakeScoringService.ModelVersion);
        freshUplift.GetProperty(LastRunStatusProperty).GetString().Should().Be(ScoringRunStatuses.Completed);
        freshUplift.GetProperty(LastRunIdProperty).GetGuid().Should().Be(runId);
        freshUplift.GetProperty(ActiveRunIdProperty).ValueKind.Should().Be(JsonValueKind.Null);
        freshUplift.GetProperty(ContactsScoredProperty).GetInt32().Should().BeGreaterThanOrEqualTo(1);
        freshUplift.GetProperty(OrdersChangedSinceLastRunProperty).GetBoolean().Should().BeFalse();
        (await ReadRunsAsync(owner.OrganizationId, token)).Should().ContainSingle();

        _factory.Clock.Advance(TimeSpan.FromMinutes(1));
        var secondOrder = await OrderApi.RecordAsync(
            admin,
            contactId,
            _factory.Clock.GetUtcNow().AddHours(-1),
            OrderTotal,
            token);
        secondOrder.StatusCode.Should().Be(HttpStatusCode.Created);
        await OutboxDelivery.DeliverDueAsync<CrmDbContext>(_factory.Services, token);

        var stale = await GetStatusAsync(admin, token);
        var staleUplift = stale.GetProperty(UpliftProperty);
        staleUplift.GetProperty(FreshnessProperty).GetString().Should().Be(ScoringFreshnessStatuses.StaleOrdersChanged);
        staleUplift.GetProperty(OrdersChangedSinceLastRunProperty).GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task ScoringStatus_HidesMlIdentifiersFromCallerWithoutMlViewPermission()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        await EnableMlAsync(admin, token);
        await SyncModelsAsync(token);
        await CreateOrderedContactAsync(admin, token);
        await OutboxDelivery.DeliverDueAsync<CrmDbContext>(_factory.Services, token);
        var runId = await StartRunAsync(admin, UpliftKind, token);
        await RunScoringJobAsync(owner.OrganizationId, runId, token);

        var rep = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.SalesRepRoleId, token);
        using var repClient = CrmApi.Client(_factory, rep.AccessToken);
        var status = await GetStatusAsync(repClient, token);

        status.GetProperty(MlEnabledProperty).GetBoolean().Should().BeTrue();
        status.GetProperty(ScheduleEnabledProperty).GetBoolean().Should().BeTrue();
        status.GetProperty(DailyRunLocalHourProperty).GetInt32().Should().Be(3);
        status.GetProperty(OrdersChangedAtProperty).ValueKind.Should().NotBe(JsonValueKind.Null);
        var uplift = status.GetProperty(UpliftProperty);
        uplift.GetProperty(FreshnessProperty).GetString().Should().Be(ScoringFreshnessStatuses.Fresh);
        uplift.GetProperty(LastCompletedAtProperty).ValueKind.Should().NotBe(JsonValueKind.Null);
        uplift.GetProperty(OrdersChangedSinceLastRunProperty).GetBoolean().Should().BeFalse();
        uplift.GetProperty(EffectiveModelVersionProperty).ValueKind.Should().Be(JsonValueKind.Null);
        uplift.GetProperty(LastCompletedModelVersionProperty).ValueKind.Should().Be(JsonValueKind.Null);
        uplift.GetProperty(LastRunStatusProperty).ValueKind.Should().Be(JsonValueKind.Null);
        uplift.GetProperty(LastRunIdProperty).ValueKind.Should().Be(JsonValueKind.Null);
        uplift.GetProperty(ActiveRunIdProperty).ValueKind.Should().Be(JsonValueKind.Null);
        uplift.GetProperty(ContactsScoredProperty).ValueKind.Should().Be(JsonValueKind.Null);
        var clv = status.GetProperty(ClvProperty);
        clv.GetProperty(FreshnessProperty).GetString().Should().Be(ScoringFreshnessStatuses.NoModel);
        clv.GetProperty(EffectiveModelVersionProperty).ValueKind.Should().Be(JsonValueKind.Null);
        clv.GetProperty(LastCompletedModelVersionProperty).ValueKind.Should().Be(JsonValueKind.Null);
        clv.GetProperty(LastRunStatusProperty).ValueKind.Should().Be(JsonValueKind.Null);
        clv.GetProperty(LastRunIdProperty).ValueKind.Should().Be(JsonValueKind.Null);
        clv.GetProperty(ActiveRunIdProperty).ValueKind.Should().Be(JsonValueKind.Null);
        clv.GetProperty(ContactsScoredProperty).ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Sweep_SkipsWhenMlDisabled_EnqueuesOnlyPastDebounce_AndSkipsWhileRunIsActive()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        await SyncModelsAsync(token);
        await RunSweepAsync(token);
        CountRunJobs(owner.OrganizationId).Should().Be(0, "ML is disabled");

        await EnableMlAsync(admin, token);
        await CreateOrderedContactAsync(admin, token);
        await OutboxDelivery.DeliverDueAsync<CrmDbContext>(_factory.Services, token);
        var initialRunId = await StartRunAsync(admin, UpliftKind, token);
        await RunScoringJobAsync(owner.OrganizationId, initialRunId, token);
        var baselineJobs = CountRunJobs(owner.OrganizationId);

        _factory.Clock.Advance(TimeSpan.FromHours(2));
        var order = await OrderApi.RecordAsync(
            admin,
            CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactFaker.Create(), token)),
            _factory.Clock.GetUtcNow().AddHours(-1),
            OrderTotal,
            token);
        order.StatusCode.Should().Be(HttpStatusCode.Created);
        await OutboxDelivery.DeliverDueAsync<CrmDbContext>(_factory.Services, token);

        await RunSweepAsync(token);
        CountRunJobs(owner.OrganizationId).Should().Be(baselineJobs, "the order change is still inside the debounce");

        _factory.Clock.Advance(TimeSpan.FromMinutes(16));
        await RunSweepAsync(token);
        CountRunJobs(owner.OrganizationId).Should().Be(baselineJobs + 1);
        var runs = await ReadRunsAsync(owner.OrganizationId, token);
        runs.Should().HaveCount(2);
        var scheduled = runs.OrderByDescending(run => run.StartedAt).First();
        scheduled.Status.Should().Be(ScoringRunStatuses.Queued);
        scheduled.StartedBy.Should().BeNull();
        scheduled.ModelName.Should().Be(FakeScoringService.ModelName);
        scheduled.ModelVersion.Should().Be(FakeScoringService.ModelVersion);
        scheduled.FeatureSchemaVersion.Should().Be(FakeScoringService.FeatureSchemaVersion);

        await RunSweepAsync(token);
        CountRunJobs(owner.OrganizationId).Should().Be(baselineJobs + 1, "the queued run already holds the kind's active slot");
    }

    [Fact]
    public async Task Sweep_HonorsCooldownAfterACompletedRunPastDebounce()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        await EnableMlAsync(admin, token);
        await SyncModelsAsync(token);
        var contactId = await CreateOrderedContactAsync(admin, token);
        await OutboxDelivery.DeliverDueAsync<CrmDbContext>(_factory.Services, token);
        var initialRunId = await StartRunAsync(admin, UpliftKind, token);
        await RunScoringJobAsync(owner.OrganizationId, initialRunId, token);
        var baselineJobs = CountRunJobs(owner.OrganizationId);

        _factory.Clock.Advance(TimeSpan.FromMinutes(1));
        var order = await OrderApi.RecordAsync(
            admin,
            contactId,
            _factory.Clock.GetUtcNow().AddHours(-1),
            OrderTotal,
            token);
        order.StatusCode.Should().Be(HttpStatusCode.Created);
        await OutboxDelivery.DeliverDueAsync<CrmDbContext>(_factory.Services, token);

        _factory.Clock.Advance(TimeSpan.FromMinutes(16));
        await RunSweepAsync(token);
        CountRunJobs(owner.OrganizationId).Should().Be(baselineJobs, "the previous run finished less than the minimum interval ago");

        _factory.Clock.Advance(TimeSpan.FromMinutes(45));
        await RunSweepAsync(token);
        CountRunJobs(owner.OrganizationId).Should().Be(baselineJobs + 1);
    }

    [Fact]
    public async Task Sweep_QueuesOnANewLocalDayOnlyAfterTheDailyHour()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        await EnableMlAsync(admin, token);
        await SyncModelsAsync(token);
        await CreateOrderedContactAsync(admin, token);
        await OutboxDelivery.DeliverDueAsync<CrmDbContext>(_factory.Services, token);
        var initialRunId = await StartRunAsync(admin, UpliftKind, token);
        await RunScoringJobAsync(owner.OrganizationId, initialRunId, token);
        var baselineJobs = CountRunJobs(owner.OrganizationId);

        var current = _factory.Clock.GetUtcNow();
        var nextDay = DateOnly.FromDateTime(current.UtcDateTime).AddDays(1);
        var beforeHour = new DateTimeOffset(nextDay.Year, nextDay.Month, nextDay.Day, 2, 59, 0, TimeSpan.Zero);
        _factory.Clock.Advance(beforeHour - current);
        await RunSweepAsync(token);
        CountRunJobs(owner.OrganizationId).Should().Be(baselineJobs, "the local hour is before the daily hour");

        _factory.Clock.Advance(TimeSpan.FromMinutes(1));
        await RunSweepAsync(token);
        CountRunJobs(owner.OrganizationId).Should().Be(baselineJobs + 1);
        var scheduled = (await ReadRunsAsync(owner.OrganizationId, token)).OrderByDescending(run => run.StartedAt).First();
        scheduled.StartedBy.Should().BeNull();
        scheduled.Status.Should().Be(ScoringRunStatuses.Queued);
    }

    private static async Task<JsonElement> GetStatusAsync(HttpClient admin, CancellationToken cancellationToken)
    {
        var response = await admin.GetAsync(InsightsRoutes.ScoringStatus, cancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return await AuthTestClient.ReadJsonAsync(response, cancellationToken);
    }

    private static async Task EnableMlAsync(HttpClient admin, CancellationToken cancellationToken)
    {
        var response = await admin.PutAsJsonAsync(InsightsRoutes.MlSettings, new { mlEnabled = true, version = 0 }, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    private async Task SyncModelsAsync(CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ScoringModelsSyncJob>().ExecuteAsync(null, cancellationToken);
    }

    private async Task<Guid> CreateOrderedContactAsync(HttpClient admin, CancellationToken cancellationToken)
    {
        var contactId = CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, ContactFaker.Create(), cancellationToken));
        var order = await OrderApi.RecordAsync(
            admin,
            contactId,
            _factory.Clock.GetUtcNow().AddHours(-1),
            OrderTotal,
            cancellationToken);
        order.StatusCode.Should().Be(HttpStatusCode.Created);
        return contactId;
    }

    private static async Task<Guid> StartRunAsync(HttpClient admin, string kind, CancellationToken cancellationToken)
    {
        var response = await admin.PostAsJsonAsync(InsightsRoutes.ScoringRuns, new { kind }, cancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        return (await AuthTestClient.ReadJsonAsync(response, cancellationToken)).GetProperty(IdProperty).GetGuid();
    }

    private async Task RunScoringJobAsync(Guid organizationId, Guid runId, CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<RunScoringJob>().ExecuteAsync(organizationId, runId, cancellationToken);
    }

    private async Task RunSweepAsync(CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<InsightsScheduledScoringSweepJob>().ExecuteAsync(null, cancellationToken);
    }

    private int CountRunJobs(Guid organizationId) =>
        _jobs.Created.Count(job => job.Type == typeof(RunScoringJob) && job.Args.Contains(organizationId));

    private async Task<List<ScoringRun>> ReadRunsAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        var tenant = scope.ServiceProvider.GetRequiredService<IMutableTenantContext>();
        var db = scope.ServiceProvider.GetRequiredService<InsightsDbContext>();
        tenant.Set(organizationId);
        try
        {
            return await db.ScoringRuns.AsNoTracking()
                .Where(run => run.Kind == UpliftKind)
                .OrderBy(run => run.StartedAt)
                .ToListAsync(cancellationToken);
        }
        finally
        {
            tenant.Clear();
        }
    }
}
