using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Hangfire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Parley.Api.Controllers.Insights;
using Parley.Identity.Authorization.Seed;
using Parley.Insights.Contracts.Errors;
using Parley.Insights.Features.Clv.Refit.Run;
using Parley.Insights.Features.Scoring.Client;
using Parley.Insights.Features.Scoring.Models;
using Parley.Insights.Features.Scoring.Run;
using Parley.IntegrationTests.Crm.Support;
using Parley.IntegrationTests.Identity.Support;
using Parley.IntegrationTests.Infrastructure.Auth;
using Parley.IntegrationTests.Infrastructure.Fixtures;
using Parley.IntegrationTests.Infrastructure.Hosting;
using Parley.IntegrationTests.Insights.Scoring.Support;
using Xunit;

namespace Parley.IntegrationTests.Insights.Scoring;

/// <summary>
/// Per-organization CLV refit end to end, with the scoring service replaced by <see cref="FakeScoringService"/>: readiness
/// thresholds, start validation and permissions, the background runner registering an organization-owned model, tenant
/// isolation of the shared registry, and CLV uncertainty and cold-start fields through the contact scores API.
/// </summary>
public sealed class ClvRefitIntegrationTests(PostgresFixture postgres, MailpitFixture mailpit) : IAsyncLifetime
{
    private const string ApiKey = "test-key";

    private const string ClvKind = "clv";

    private const string DefaultCountry = "DE";

    private const decimal OrderAmount = 100m;

    private const string IdProperty = "id";

    private const string StatusProperty = "status";

    private const string ModelVersionProperty = "modelVersion";

    private const string CustomersUsedProperty = "customersUsed";

    private const string RepeatCustomersUsedProperty = "repeatCustomersUsed";

    private const string ErrorCodeProperty = "errorCode";

    private const string StartedAtProperty = "startedAt";

    private const string CompletedAtProperty = "completedAt";

    private const string MlEnabledProperty = "mlEnabled";

    private const string ReadyProperty = "ready";

    private const string CustomersCountProperty = "customersCount";

    private const string MinimumCustomersProperty = "minimumCustomers";

    private const string MaximumCustomersProperty = "maximumCustomers";

    private const string RepeatCustomersCountProperty = "repeatCustomersCount";

    private const string MinimumRepeatCustomersProperty = "minimumRepeatCustomers";

    private const string ActiveRunIdProperty = "activeRunId";

    private const string LatestRunProperty = "latestRun";

    private const string ModelNameProperty = "modelName";

    private const string VersionProperty = "version";

    private const string ProvenanceProperty = "provenance";

    private const string IsOrganizationOwnedProperty = "isOrganizationOwned";

    private const string IsDefaultProperty = "isDefault";

    private const string MetricsProperty = "metrics";

    private const string CodeProperty = "code";

    private const string ScoresProperty = "scores";

    private const string KindProperty = "kind";

    private const string ValueProperty = "value";

    private const string ClvLowProperty = "clvLow";

    private const string ClvHighProperty = "clvHigh";

    private const string IsColdStartProperty = "isColdStart";

    private static readonly TimeSpan ThirtyDays = TimeSpan.FromDays(30);

    private readonly FakeScoringService _scoring = new();

    private IdentityApiFactory _factory = null!;

    private RecordingBackgroundJobClient _jobs = null!;

    private string _connectionString = null!;

    public async ValueTask InitializeAsync()
    {
        await postgres.ResetDataAsync(TestContext.Current.CancellationToken);
        _connectionString = postgres.ConnectionString;
        _scoring.IncludeClvModel = true;
        _factory = new IdentityApiFactory(
            postgres,
            mailpit,
            extraConfiguration: new Dictionary<string, string?>
            {
                ["Insights:Scoring:ApiKey"] = ApiKey,
                ["Insights:ClvRefit:MinimumCustomers"] = "2",
                ["Insights:ClvRefit:MinimumRepeatCustomers"] = "1",
                ["Insights:ClvRefit:MaximumCustomers"] = "100",
                ["Insights:ClvRefit:BootstrapReplicates"] = "10",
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
                services.AddHttpClient<ClvRefitServiceClient>()
                    .ConfigurePrimaryHttpMessageHandler(() => _scoring);
            });
    }

    public ValueTask DisposeAsync()
    {
        _factory.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Readiness_FollowsTheMlSwitchAndCustomerThresholds()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);

        var disabled = await ReadReadinessAsync(admin, token);
        disabled.GetProperty(MlEnabledProperty).GetBoolean().Should().BeFalse();
        disabled.GetProperty(ReadyProperty).GetBoolean().Should().BeFalse();
        disabled.GetProperty(CustomersCountProperty).GetInt32().Should().Be(0);
        disabled.GetProperty(MinimumCustomersProperty).GetInt32().Should().Be(2);
        disabled.GetProperty(MaximumCustomersProperty).GetInt32().Should().Be(100);
        disabled.GetProperty(RepeatCustomersCountProperty).GetInt32().Should().Be(0);
        disabled.GetProperty(MinimumRepeatCustomersProperty).GetInt32().Should().Be(1);
        disabled.GetProperty(ActiveRunIdProperty).ValueKind.Should().Be(JsonValueKind.Null);
        disabled.GetProperty(LatestRunProperty).ValueKind.Should().Be(JsonValueKind.Null);

        await EnableMlAsync(admin, token);
        await CreateContactAsync(admin, "Single", null, token, orderDays: [30]);
        var belowThresholds = await ReadReadinessAsync(admin, token);
        belowThresholds.GetProperty(MlEnabledProperty).GetBoolean().Should().BeTrue();
        belowThresholds.GetProperty(CustomersCountProperty).GetInt32().Should().Be(1);
        belowThresholds.GetProperty(RepeatCustomersCountProperty).GetInt32().Should().Be(0);
        belowThresholds.GetProperty(ReadyProperty).GetBoolean().Should().BeFalse();

        await CreateContactAsync(admin, "Repeat", null, token, orderDays: [60, 30]);
        var ready = await ReadReadinessAsync(admin, token);
        ready.GetProperty(CustomersCountProperty).GetInt32().Should().Be(2);
        ready.GetProperty(RepeatCustomersCountProperty).GetInt32().Should().Be(1);
        ready.GetProperty(ReadyProperty).GetBoolean().Should().BeTrue();

        var runId = await StartRefitAsync(admin, token);
        var active = await ReadReadinessAsync(admin, token);
        active.GetProperty(ActiveRunIdProperty).GetGuid().Should().Be(runId);
        active.GetProperty(ReadyProperty).GetBoolean().Should().BeFalse("an active refit blocks another start");
        active.GetProperty(LatestRunProperty).GetProperty(StatusProperty).GetString().Should().Be("queued");

        await RunRefitJobAsync(owner.OrganizationId, runId, token);
        var completed = await ReadReadinessAsync(admin, token);
        completed.GetProperty(ActiveRunIdProperty).ValueKind.Should().Be(JsonValueKind.Null);
        completed.GetProperty(ReadyProperty).GetBoolean().Should().BeTrue();
        completed.GetProperty(LatestRunProperty).GetProperty(IdProperty).GetGuid().Should().Be(runId);
        completed.GetProperty(LatestRunProperty).GetProperty(StatusProperty).GetString().Should().Be("completed");
    }

    [Fact]
    public async Task StartRefit_RequiresManagePermission_ChecksMlAndData_AndRejectsDuplicateActiveRun()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var marketer = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.MarketerRoleId, token);

        using var marketerClient = CrmApi.Client(_factory, marketer.AccessToken);
        var forbidden = await marketerClient.PostAsync(InsightsRoutes.ClvRefitRuns, null, token);
        forbidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var disabled = await admin.PostAsync(InsightsRoutes.ClvRefitRuns, null, token);
        disabled.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CrmApi.ErrorCodeAsync(disabled, token)).Should().Be(InsightsErrorCodes.ClvRefitMlDisabled);

        await EnableMlAsync(admin, token);
        var insufficient = await admin.PostAsync(InsightsRoutes.ClvRefitRuns, null, token);
        insufficient.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CrmApi.ErrorCodeAsync(insufficient, token)).Should().Be(InsightsErrorCodes.ClvRefitInsufficientData);

        await CreateContactAsync(admin, "Single", null, token, orderDays: [30]);
        await CreateContactAsync(admin, "Repeat", null, token, orderDays: [60, 30]);
        var jobsBefore = _jobs.Created.Count;
        var started = await admin.PostAsync(InsightsRoutes.ClvRefitRuns, null, token);

        started.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var body = await AuthTestClient.ReadJsonAsync(started, token);
        var runId = body.GetProperty(IdProperty).GetGuid();
        body.GetProperty(StatusProperty).GetString().Should().Be("queued");
        started.Headers.Location.Should().NotBeNull();
        started.Headers.Location!.ToString().Should().Be($"insights/clv-refit-runs/{runId:D}");
        _jobs.Created.Skip(jobsBefore).Should().Contain(job => job.Type == typeof(RunClvRefitJob));

        var duplicate = await admin.PostAsync(InsightsRoutes.ClvRefitRuns, null, token);
        duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await CrmApi.ErrorCodeAsync(duplicate, token)).Should().Be(InsightsErrorCodes.ClvRefitAlreadyRunning);
    }

    [Fact]
    public async Task CompletedRefit_RegistersTheOrganizationModel_AndExposesTheRun()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        await EnableMlAsync(admin, token);
        await SyncModelsAsync(token);
        await CreateContactAsync(admin, "Single", null, token, orderDays: [30]);
        await CreateContactAsync(admin, "Repeat", null, token, orderDays: [60, 30]);

        var runId = await StartRefitAsync(admin, token);
        await RunRefitJobAsync(owner.OrganizationId, runId, token);

        var run = await ReadRunAsync(admin, runId, token);
        run.GetProperty(StatusProperty).GetString().Should().Be("completed");
        var modelVersion = run.GetProperty(ModelVersionProperty).GetString();
        modelVersion.Should().NotBeNullOrWhiteSpace();
        run.GetProperty(CustomersUsedProperty).GetInt32().Should().Be(2);
        run.GetProperty(RepeatCustomersUsedProperty).GetInt32().Should().Be(1);
        run.GetProperty(ErrorCodeProperty).ValueKind.Should().Be(JsonValueKind.Null);
        run.GetProperty(StartedAtProperty).ValueKind.Should().NotBe(JsonValueKind.Null);
        run.GetProperty(CompletedAtProperty).ValueKind.Should().NotBe(JsonValueKind.Null);

        var models = await AuthTestClient.ReadJsonAsync(await admin.GetAsync(InsightsRoutes.Models, token), token);
        var orgModel = models.EnumerateArray().Single(model => model.GetProperty(VersionProperty).GetString() == modelVersion);
        orgModel.GetProperty(ModelNameProperty).GetString().Should().Be(FakeScoringService.ClvModelName);
        orgModel.GetProperty(KindProperty).GetString().Should().Be(ClvKind);
        orgModel.GetProperty(ProvenanceProperty).GetString().Should().Be(FakeScoringService.OrgProvenance);
        orgModel.GetProperty(IsOrganizationOwnedProperty).GetBoolean().Should().BeTrue();
        orgModel.GetProperty(IsDefaultProperty).GetBoolean().Should().BeFalse();
        orgModel.GetProperty(MetricsProperty).GetProperty("customers").GetInt32().Should().Be(2);
        models.EnumerateArray()
            .Where(model => model.GetProperty(VersionProperty).GetString() != modelVersion)
            .Should().OnlyContain(model => !model.GetProperty(IsOrganizationOwnedProperty).GetBoolean());
    }

    [Theory]
    [InlineData(FakeScoringService.FitFailureInsufficientData, InsightsErrorCodes.ClvRefitInsufficientData)]
    [InlineData(FakeScoringService.FitFailureConvergenceFailed, InsightsErrorCodes.ClvRefitConvergenceFailed)]
    [InlineData(FakeScoringService.FitFailureServerError, InsightsErrorCodes.ScoringServiceUnavailable)]
    public async Task RefitFailure_MarksTheRunFailedWithTheMappedCode(string fitFailure, string expectedCode)
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        await EnableMlAsync(admin, token);
        await CreateContactAsync(admin, "Single", null, token, orderDays: [30]);
        await CreateContactAsync(admin, "Repeat", null, token, orderDays: [60, 30]);
        var runId = await StartRefitAsync(admin, token);
        _scoring.FitFailure = fitFailure;
        try
        {
            await RunRefitJobAsync(owner.OrganizationId, runId, token);
        }
        finally
        {
            _scoring.FitFailure = null;
        }

        var run = await ReadRunAsync(admin, runId, token);
        run.GetProperty(StatusProperty).GetString().Should().Be("failed");
        run.GetProperty(ErrorCodeProperty).GetString().Should().Be(expectedCode);
        run.GetProperty(ModelVersionProperty).ValueKind.Should().Be(JsonValueKind.Null);
        run.GetProperty(CompletedAtProperty).ValueKind.Should().NotBe(JsonValueKind.Null);
        var models = await AuthTestClient.ReadJsonAsync(await admin.GetAsync(InsightsRoutes.Models, token), token);
        models.EnumerateArray().Should().NotContain(model => model.GetProperty(IsOrganizationOwnedProperty).GetBoolean());
    }

    [Fact]
    public async Task StaleRefit_IsFailedBySweep_AndItsOrganizationCanStartAgain()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        await EnableMlAsync(admin, token);
        await CreateContactAsync(admin, "Single", null, token, orderDays: [30]);
        await CreateContactAsync(admin, "Repeat", null, token, orderDays: [60, 30]);
        var staleRunId = await StartRefitAsync(admin, token);
        await BackdateRefitAsync(staleRunId, _factory.Clock.GetUtcNow().UtcDateTime.AddHours(-2), token);

        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ClvRefitRunSweepJob>().ExecuteAsync(null, token);
        }

        var stale = await ReadRunAsync(admin, staleRunId, token);
        stale.GetProperty(StatusProperty).GetString().Should().Be("failed");
        stale.GetProperty(ErrorCodeProperty).GetString().Should().Be(InsightsErrorCodes.ClvRefitStale);
        (await admin.PostAsync(InsightsRoutes.ClvRefitRuns, null, token)).StatusCode.Should().Be(HttpStatusCode.Accepted);
    }

    [Fact]
    public async Task TenantIsolation_HidesOrganizationModelsAndRunsFromAnotherOrganization()
    {
        var token = TestContext.Current.CancellationToken;
        var ownerA = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        var ownerB = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var adminA = CrmApi.Client(_factory, ownerA.AccessToken);
        using var adminB = CrmApi.Client(_factory, ownerB.AccessToken);
        await EnableMlAsync(adminA, token);
        await EnableMlAsync(adminB, token);
        await SyncModelsAsync(token);
        await CreateContactAsync(adminA, "Single", null, token, orderDays: [30]);
        await CreateContactAsync(adminA, "Repeat", null, token, orderDays: [60, 30]);
        var runIdA = await StartRefitAsync(adminA, token);
        await RunRefitJobAsync(ownerA.OrganizationId, runIdA, token);
        var runA = await ReadRunAsync(adminA, runIdA, token);
        var modelVersionA = runA.GetProperty(ModelVersionProperty).GetString()!;

        var modelsB = await AuthTestClient.ReadJsonAsync(await adminB.GetAsync(InsightsRoutes.Models, token), token);
        modelsB.EnumerateArray().Should().NotContain(model => model.GetProperty(VersionProperty).GetString() == modelVersionA);
        modelsB.EnumerateArray().Should().OnlyContain(model => !model.GetProperty(IsOrganizationOwnedProperty).GetBoolean());

        var runFromB = await adminB.GetAsync($"{InsightsRoutes.ClvRefitRuns}/{runIdA:D}", token);
        runFromB.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CrmApi.ErrorCodeAsync(runFromB, token)).Should().Be(InsightsErrorCodes.ClvRefitNotFound);

        var settingsB = await AuthTestClient.ReadJsonAsync(await adminB.GetAsync(InsightsRoutes.MlSettings, token), token);
        var versionB = settingsB.GetProperty("version").GetUInt32();
        var pinForeign = await adminB.PutAsJsonAsync(
            InsightsRoutes.MlSettings,
            new { mlEnabled = true, version = versionB, activeClvVersion = modelVersionA },
            token);
        pinForeign.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CrmApi.ErrorCodeAsync(pinForeign, token)).Should().Be(InsightsErrorCodes.MlSettingsModelUnknown);

        var evaluationsBefore = _scoring.EvaluationRequests;
        var evaluationFromB = await adminB.GetAsync($"{InsightsRoutes.Models}/{Uri.EscapeDataString(modelVersionA)}/evaluation", token);
        evaluationFromB.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CrmApi.ErrorCodeAsync(evaluationFromB, token)).Should().Be(InsightsErrorCodes.ScoringEvaluationNotFound);
        _scoring.EvaluationRequests.Should().Be(evaluationsBefore, "a model invisible to the organization must not reach the service");

        var readinessB = await ReadReadinessAsync(adminB, token);
        readinessB.GetProperty(LatestRunProperty).ValueKind.Should().Be(JsonValueKind.Null);
        readinessB.GetProperty(ActiveRunIdProperty).ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task RefittedModel_CanBePinnedAndScored_AndIntervalsAreHiddenWithoutMlView()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var marketer = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.MarketerRoleId, token);
        var representative = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.SalesRepRoleId, token);
        await EnableMlAsync(admin, token);
        await SyncModelsAsync(token);
        var singleContact = await CreateContactAsync(admin, "Single", representative.UserId, token, orderDays: [30]);
        var repeatContact = await CreateContactAsync(admin, "Repeat", representative.UserId, token, orderDays: [60, 30]);

        var refitRunId = await StartRefitAsync(admin, token);
        await RunRefitJobAsync(owner.OrganizationId, refitRunId, token);
        var refittedVersion = (await ReadRunAsync(admin, refitRunId, token)).GetProperty(ModelVersionProperty).GetString()!;

        var settings = await AuthTestClient.ReadJsonAsync(await admin.GetAsync(InsightsRoutes.MlSettings, token), token);
        var version = settings.GetProperty("version").GetUInt32();
        var pinned = await admin.PutAsJsonAsync(
            InsightsRoutes.MlSettings,
            new { mlEnabled = true, version, activeClvVersion = refittedVersion },
            token);
        pinned.StatusCode.Should().Be(HttpStatusCode.OK);
        var pinnedBody = await AuthTestClient.ReadJsonAsync(pinned, token);
        pinnedBody.GetProperty("activeClvVersion").GetString().Should().Be(refittedVersion);
        pinnedBody.GetProperty("effectiveClvVersion").GetString().Should().Be(refittedVersion);

        var scoringResponse = await admin.PostAsJsonAsync(InsightsRoutes.ScoringRuns, new { kind = ClvKind }, token);
        scoringResponse.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var scoringRunId = (await AuthTestClient.ReadJsonAsync(scoringResponse, token)).GetProperty(IdProperty).GetGuid();
        await RunScoringJobAsync(owner.OrganizationId, scoringRunId, token);
        var scoringRun = await AuthTestClient.ReadJsonAsync(
            await admin.GetAsync($"{InsightsRoutes.ScoringRuns}/{scoringRunId:D}", token),
            token);
        scoringRun.GetProperty(StatusProperty).GetString().Should().Be("completed");
        scoringRun.GetProperty(ModelVersionProperty).GetString().Should().Be(refittedVersion);

        var adminRepeat = await ReadClvScoreAsync(admin, repeatContact, token);
        adminRepeat.GetProperty(ValueProperty).GetDecimal().Should().Be(FakeScoringService.DefaultClv);
        adminRepeat.GetProperty(ClvLowProperty).GetDecimal().Should().Be(FakeScoringService.DefaultClv * FakeScoringService.ClvLowFactor);
        adminRepeat.GetProperty(ClvHighProperty).GetDecimal().Should().Be(FakeScoringService.DefaultClv * FakeScoringService.ClvHighFactor);
        adminRepeat.GetProperty(IsColdStartProperty).GetBoolean().Should().BeFalse();
        adminRepeat.GetProperty(ModelVersionProperty).GetString().Should().Be(refittedVersion);
        adminRepeat.GetProperty(ProvenanceProperty).GetString().Should().Be(FakeScoringService.OrgProvenance);
        var adminSingle = await ReadClvScoreAsync(admin, singleContact, token);
        adminSingle.GetProperty(IsColdStartProperty).GetBoolean().Should().BeTrue();

        using var marketerClient = CrmApi.Client(_factory, marketer.AccessToken);
        var marketerRepeat = await ReadClvScoreAsync(marketerClient, repeatContact, token);
        marketerRepeat.GetProperty(ClvLowProperty).GetDecimal().Should().Be(FakeScoringService.DefaultClv * FakeScoringService.ClvLowFactor);
        marketerRepeat.GetProperty(ClvHighProperty).GetDecimal().Should().Be(FakeScoringService.DefaultClv * FakeScoringService.ClvHighFactor);
        marketerRepeat.GetProperty(IsColdStartProperty).GetBoolean().Should().BeFalse();

        using var representativeClient = CrmApi.Client(_factory, representative.AccessToken);
        var representativeRepeat = await ReadClvScoreAsync(representativeClient, repeatContact, token);
        representativeRepeat.GetProperty(ValueProperty).ValueKind.Should().Be(JsonValueKind.Null);
        representativeRepeat.GetProperty(ClvLowProperty).ValueKind.Should().Be(JsonValueKind.Null);
        representativeRepeat.GetProperty(ClvHighProperty).ValueKind.Should().Be(JsonValueKind.Null);
        representativeRepeat.GetProperty(IsColdStartProperty).ValueKind.Should().Be(JsonValueKind.Null);
    }

    private static async Task<JsonElement> ReadReadinessAsync(HttpClient admin, CancellationToken cancellationToken)
    {
        var response = await admin.GetAsync(InsightsRoutes.ClvRefitReadiness, cancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return await AuthTestClient.ReadJsonAsync(response, cancellationToken);
    }

    private static async Task<JsonElement> ReadRunAsync(HttpClient admin, Guid runId, CancellationToken cancellationToken)
    {
        var response = await admin.GetAsync($"{InsightsRoutes.ClvRefitRuns}/{runId:D}", cancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return await AuthTestClient.ReadJsonAsync(response, cancellationToken);
    }

    private static async Task<Guid> StartRefitAsync(HttpClient admin, CancellationToken cancellationToken)
    {
        var response = await admin.PostAsync(InsightsRoutes.ClvRefitRuns, null, cancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        return (await AuthTestClient.ReadJsonAsync(response, cancellationToken)).GetProperty(IdProperty).GetGuid();
    }

    private static async Task<JsonElement> ReadClvScoreAsync(HttpClient client, Guid contactId, CancellationToken cancellationToken)
    {
        var response = await client.GetAsync($"contacts/{contactId:D}/scores", cancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await AuthTestClient.ReadJsonAsync(response, cancellationToken);
        return body.GetProperty(ScoresProperty).EnumerateArray()
            .Single(entry => entry.GetProperty(KindProperty).GetString() == ClvKind);
    }

    private async Task RunRefitJobAsync(Guid organizationId, Guid runId, CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<RunClvRefitJob>().ExecuteAsync(organizationId, runId, cancellationToken);
    }

    private async Task RunScoringJobAsync(Guid organizationId, Guid runId, CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<RunScoringJob>().ExecuteAsync(organizationId, runId, cancellationToken);
    }

    private async Task SyncModelsAsync(CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ScoringModelsSyncJob>().ExecuteAsync(null, cancellationToken);
    }

    private async Task EnableMlAsync(HttpClient admin, CancellationToken cancellationToken)
    {
        var response = await admin.PutAsJsonAsync(InsightsRoutes.MlSettings, new { mlEnabled = true, version = 0 }, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    private async Task<Guid> CreateContactAsync(
        HttpClient admin,
        string name,
        Guid? ownerUserId,
        CancellationToken cancellationToken,
        int[] orderDays)
    {
        var created = await CrmApi.CreateContactAsync(
            admin,
            new ContactBody(name, "Contact", null, null, null, DefaultCountry, null, null, ownerUserId, null),
            cancellationToken);
        var contactId = created.GetProperty(IdProperty).GetGuid();
        foreach (var days in orderDays)
        {
            await InsertOrderAsync(
                contactId,
                _factory.Clock.GetUtcNow() - TimeSpan.FromDays(days),
                OrderAmount,
                cancellationToken);
        }

        return contactId;
    }

    private async Task InsertOrderAsync(
        Guid contactId,
        DateTimeOffset orderedAt,
        decimal amount,
        CancellationToken cancellationToken)
    {
        var organizationId = await ReadOrganizationOfContactAsync(contactId, cancellationToken);
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO crm.orders
                (id, organization_id, contact_id, external_ref, ordered_at, total_amount, currency, line_count,
                 is_cancellation, source, created_at, updated_at)
            VALUES (gen_random_uuid(), @org, @contact, @reference, @ordered, @amount, @currency, 1, false, @source, @ordered, @ordered)
            """,
            connection);
        command.Parameters.AddWithValue("org", organizationId);
        command.Parameters.AddWithValue("contact", contactId);
        command.Parameters.AddWithValue("reference", $"clv-refit-{Guid.NewGuid():N}");
        command.Parameters.AddWithValue("ordered", orderedAt);
        command.Parameters.AddWithValue("amount", amount);
        command.Parameters.AddWithValue("currency", Parley.Crm.Contracts.DemoSeed.CrmDemoContract.DemoCurrency);
        command.Parameters.AddWithValue("source", Parley.Crm.Domain.Orders.OrderSources.Manual);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<Guid> ReadOrganizationOfContactAsync(Guid contactId, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT organization_id FROM crm.contacts WHERE id = @contact", connection);
        command.Parameters.AddWithValue("contact", contactId);
        return (Guid)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private async Task BackdateRefitAsync(Guid runId, DateTime createdAt, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("UPDATE insights.clv_refit_runs SET created_at = @created WHERE id = @id", connection);
        command.Parameters.AddWithValue("created", createdAt);
        command.Parameters.AddWithValue("id", runId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
