using System.Globalization;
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
using Parley.Identity.Domain.Organizations;
using Parley.Insights.Contracts.Clv;
using Parley.Insights.Contracts.Errors;
using Parley.Insights.Features.Daily;
using Parley.Insights.Features.Priority.Rebuild;
using Parley.Insights.Features.Scoring.Client;
using Parley.Insights.Features.Scoring.Models;
using Parley.Insights.Features.Scoring.Run;
using Parley.Insights.Persistence;
using Parley.Insights.Shared;
using Parley.IntegrationTests.Crm.Support;
using Parley.IntegrationTests.Identity.Support;
using Parley.IntegrationTests.Infrastructure.Auth;
using Parley.IntegrationTests.Infrastructure.Fixtures;
using Parley.IntegrationTests.Infrastructure.Hosting;
using Parley.IntegrationTests.Insights.Scoring.Support;
using Parley.IntegrationTests.Outbox.Support;
using Xunit;

namespace Parley.IntegrationTests.Insights.Scoring;

/// <summary>
/// CLV decisions end to end: active CLV model and economics on the ML settings, CLV quadrant stamping on a scoring run,
/// and the normalized priority list with the ML visibility matrix.
/// </summary>
public sealed class ClvDecisionsIntegrationTests(PostgresFixture postgres, MailpitFixture mailpit) : IAsyncLifetime
{
    private const string ApiKey = "test-key";

    private const string ValueProperty = "value";

    private const string UpliftValueProperty = "upliftValue";

    private const string ExpectedValueProperty = "expectedValue";

    private const string ClvValueProperty = "clvValue";

    private const string ClvSegmentProperty = "clvSegment";

    private const string CurrencyProperty = "currency";

    private const string ItemsProperty = "items";

    private const string ContactIdProperty = "contactId";

    private const string ModeProperty = "mode";

    private const string MlEnabledProperty = "mlEnabled";

    private const string VersionProperty = "version";

    private const string ContactCostProperty = "contactCost";

    private const string DefaultConversionValueProperty = "defaultConversionValue";

    private const string ActiveClvVersionProperty = "activeClvVersion";

    private const string EffectiveClvVersionProperty = "effectiveClvVersion";

    private const string CodeProperty = "code";

    private const string ScoresProperty = "scores";

    private const string UpliftKind = "uplift";

    private const string ClvKind = "clv";

    private const string DefaultCountry = "DE";

    private const decimal OrderAmount = 100m;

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
    public async Task MlSettings_PinsAndClearsActiveClvVersion_PersistsEconomics_AndEnqueuesPriorityRebuild()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        await SyncModelsAsync(token);

        var initialResponse = await admin.GetAsync(InsightsRoutes.MlSettings, token);
        initialResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var initial = await AuthTestClient.ReadJsonAsync(initialResponse, token);
        initial.GetProperty(ActiveClvVersionProperty).ValueKind.Should().Be(JsonValueKind.Null);
        initial.GetProperty(EffectiveClvVersionProperty).GetString().Should().Be(FakeScoringService.ClvModelVersion);
        initial.GetProperty(ContactCostProperty).GetDecimal().Should().Be(0m);
        initial.GetProperty(DefaultConversionValueProperty).ValueKind.Should().Be(JsonValueKind.Null);
        initial.GetProperty(CurrencyProperty).GetString().Should().Be(OrganizationDefaults.Currency);
        var version = initial.GetProperty(VersionProperty).GetUInt32();

        var jobsBefore = _jobs.Created.Count;
        var pinnedResponse = await admin.PutAsJsonAsync(
            InsightsRoutes.MlSettings,
            new
            {
                mlEnabled = true,
                version,
                activeClvVersion = FakeScoringService.ClvModelVersion,
                contactCost = 12.34m,
                defaultConversionValue = 56.78m,
            },
            token);
        pinnedResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var pinned = await AuthTestClient.ReadJsonAsync(pinnedResponse, token);
        pinned.GetProperty(ActiveClvVersionProperty).GetString().Should().Be(FakeScoringService.ClvModelVersion);
        pinned.GetProperty(EffectiveClvVersionProperty).GetString().Should().Be(FakeScoringService.ClvModelVersion);
        pinned.GetProperty(ContactCostProperty).GetDecimal().Should().Be(12.34m);
        pinned.GetProperty(DefaultConversionValueProperty).GetDecimal().Should().Be(56.78m);
        pinned.GetProperty(CurrencyProperty).GetString().Should().Be(OrganizationDefaults.Currency);
        await OutboxDelivery.DeliverDueAsync<InsightsDbContext>(_factory.Services, token);
        _jobs.Created.Skip(jobsBefore).Should().Contain(job => job.Type == typeof(InsightsPriorityRebuildJob),
            "changing the economics or active model rebuilds the priority list");

        var unknown = await admin.PutAsJsonAsync(
            InsightsRoutes.MlSettings,
            new { mlEnabled = true, version = pinned.GetProperty(VersionProperty).GetUInt32(), activeClvVersion = "no-such-clv" },
            token);
        unknown.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CrmApi.ErrorCodeAsync(unknown, token)).Should().Be(InsightsErrorCodes.MlSettingsModelUnknown);

        var upliftVersionAsClv = await admin.PutAsJsonAsync(
            InsightsRoutes.MlSettings,
            new { mlEnabled = true, version = pinned.GetProperty(VersionProperty).GetUInt32(), activeClvVersion = FakeScoringService.ModelVersion },
            token);
        upliftVersionAsClv.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CrmApi.ErrorCodeAsync(upliftVersionAsClv, token)).Should().Be(InsightsErrorCodes.MlSettingsModelUnknown);

        var keptResponse = await admin.PutAsJsonAsync(
            InsightsRoutes.MlSettings,
            new { mlEnabled = true, version = pinned.GetProperty(VersionProperty).GetUInt32() },
            token);
        keptResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var kept = await AuthTestClient.ReadJsonAsync(keptResponse, token);
        kept.GetProperty(ActiveClvVersionProperty).GetString().Should().Be(FakeScoringService.ClvModelVersion);
        kept.GetProperty(ContactCostProperty).GetDecimal().Should().Be(12.34m);
        kept.GetProperty(DefaultConversionValueProperty).GetDecimal().Should().Be(56.78m);

        var clearedResponse = await admin.PutAsJsonAsync(
            InsightsRoutes.MlSettings,
            new
            {
                mlEnabled = true,
                version = kept.GetProperty(VersionProperty).GetUInt32(),
                activeClvVersion = (string?)null,
                defaultConversionValue = (decimal?)null,
            },
            token);
        clearedResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var cleared = await AuthTestClient.ReadJsonAsync(clearedResponse, token);
        cleared.GetProperty(ActiveClvVersionProperty).ValueKind.Should().Be(JsonValueKind.Null);
        cleared.GetProperty(EffectiveClvVersionProperty).GetString().Should().Be(FakeScoringService.ClvModelVersion);
        cleared.GetProperty(DefaultConversionValueProperty).ValueKind.Should().Be(JsonValueKind.Null);
        cleared.GetProperty(ContactCostProperty).GetDecimal().Should().Be(12.34m, "omitted contact cost is kept");

        var currentVersion = cleared.GetProperty(VersionProperty).GetUInt32();
        var negativeCost = await admin.PutAsJsonAsync(
            InsightsRoutes.MlSettings,
            new { mlEnabled = true, version = currentVersion, contactCost = -1m },
            token);
        negativeCost.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CrmApi.ErrorCodeAsync(negativeCost, token)).Should().Be(InsightsErrorCodes.MlSettingsContactCostInvalid);

        var extraDecimals = await admin.PutAsJsonAsync(
            InsightsRoutes.MlSettings,
            new { mlEnabled = true, version = currentVersion, contactCost = 1.234m },
            token);
        extraDecimals.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CrmApi.ErrorCodeAsync(extraDecimals, token)).Should().Be(InsightsErrorCodes.MlSettingsContactCostInvalid);

        var zeroConversion = await admin.PutAsJsonAsync(
            InsightsRoutes.MlSettings,
            new { mlEnabled = true, version = currentVersion, defaultConversionValue = 0m },
            token);
        zeroConversion.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CrmApi.ErrorCodeAsync(zeroConversion, token)).Should().Be(InsightsErrorCodes.MlSettingsConversionValueInvalid);

        var hugeConversion = await admin.PutAsJsonAsync(
            InsightsRoutes.MlSettings,
            new { mlEnabled = true, version = currentVersion, defaultConversionValue = 2_000_000m },
            token);
        hugeConversion.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CrmApi.ErrorCodeAsync(hugeConversion, token)).Should().Be(InsightsErrorCodes.MlSettingsConversionValueInvalid);
    }

    [Fact]
    public async Task ClvRun_StampsFourQuadrants_IntoLatestScores_AndContactScoresView()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var representative = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.SalesRepRoleId, token);
        await EnableMlAsync(admin, token);
        await SyncModelsAsync(token);

        var expected = new (decimal Clv, decimal PAlive, string Segment)[]
        {
            (300m, 0.9m, ClvSegmentNames.HighValueActive),
            (200m, 0.2m, ClvSegmentNames.HighValueAtRisk),
            (60m, 0.8m, ClvSegmentNames.LowValueActive),
            (50m, 0.1m, ClvSegmentNames.LowValueAtRisk),
        };
        var contacts = new List<Guid>();
        foreach (var entry in expected)
        {
            var contactId = await CreateContactAsync(admin, $"Clv{contacts.Count}", representative.UserId, token);
            await InsertOrderAsync(owner.OrganizationId, contactId, token);
            _scoring.ClvScores[contactId.ToString("D")] = (entry.Clv, entry.PAlive);
            contacts.Add(contactId);
        }

        var runId = await StartRunAsync(admin, ClvKind, token);
        await RunJobAsync(owner.OrganizationId, runId, token);

        for (var index = 0; index < contacts.Count; index++)
        {
            var stored = await ReadLatestScoreSegmentAsync(owner.OrganizationId, contacts[index], token);
            stored.Should().Be(expected[index].Segment, "the scoring run stamps the CLV quadrant into the live payload");

            var adminView = await AuthTestClient.ReadJsonAsync(
                await admin.GetAsync($"contacts/{contacts[index]:D}/scores", token),
                token);
            adminView.GetProperty(ClvSegmentProperty).GetString().Should().Be(expected[index].Segment);
        }

        using var representativeClient = CrmApi.Client(_factory, representative.AccessToken);
        var representativeView = await AuthTestClient.ReadJsonAsync(
            await representativeClient.GetAsync($"contacts/{contacts[0]:D}/scores", token),
            token);
        representativeView.GetProperty(ClvSegmentProperty).GetString().Should().Be(ClvSegmentNames.HighValueActive,
            "the CLV segment chip is visible without the ML view permission");
        representativeView.GetProperty(ScoresProperty).EnumerateArray()
            .Should().OnlyContain(entry => entry.GetProperty(ValueProperty).ValueKind == JsonValueKind.Null);
    }

    [Fact]
    public async Task Priority_ReturnsNormalizedValuesAndCurrency_AndHidesEveryNumberWithoutMlView()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var marketer = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.MarketerRoleId, token);
        var representative = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.SalesRepRoleId, token);
        await EnableMlAsync(admin, token);
        await SyncModelsAsync(token);
        var version = await ReadMlVersionAsync(admin, token);
        (await admin.PutAsJsonAsync(
            InsightsRoutes.MlSettings,
            new { mlEnabled = true, version, contactCost = 5m, defaultConversionValue = 100m },
            token)).StatusCode.Should().Be(HttpStatusCode.OK);

        var clvValues = new (decimal Clv, decimal PAlive, string Segment)[]
        {
            (300m, 0.9m, ClvSegmentNames.HighValueActive),
            (100m, 0.2m, ClvSegmentNames.HighValueAtRisk),
            (50m, 0.8m, ClvSegmentNames.LowValueActive),
        };
        var contacts = new List<Guid>();
        foreach (var entry in clvValues)
        {
            var contactId = await CreateContactAsync(admin, $"Priority{contacts.Count}", representative.UserId, token);
            await InsertOrderAsync(owner.OrganizationId, contactId, token);
            _scoring.ClvScores[contactId.ToString("D")] = (entry.Clv, entry.PAlive);
            contacts.Add(contactId);
        }

        await RunJobAsync(owner.OrganizationId, await StartRunAsync(admin, UpliftKind, token), token);
        await RunJobAsync(owner.OrganizationId, await StartRunAsync(admin, ClvKind, token), token);
        await RunDailyJobAsync(owner.OrganizationId, token);

        var adminPage = await AuthTestClient.ReadJsonAsync(
            await admin.GetAsync($"{InsightsRoutes.Priority}?limit=20", token),
            token);
        adminPage.GetProperty(CurrencyProperty).GetString().Should().Be(OrganizationDefaults.Currency);
        var adminItems = adminPage.GetProperty(ItemsProperty).EnumerateArray().ToList();
        adminItems.Should().HaveCount(3);
        adminItems.Should().OnlyContain(item => item.GetProperty(ModeProperty).GetString() == "ml"
            && item.GetProperty(ValueProperty).ValueKind == JsonValueKind.Number
            && item.GetProperty(UpliftValueProperty).ValueKind == JsonValueKind.Number
            && item.GetProperty(ExpectedValueProperty).ValueKind == JsonValueKind.Number
            && item.GetProperty(ClvValueProperty).ValueKind == JsonValueKind.Number
            && item.GetProperty(ClvSegmentProperty).ValueKind == JsonValueKind.String);
        var highValueItem = adminItems.Single(item => item.GetProperty(ContactIdProperty).GetGuid() == contacts[0]);
        highValueItem.GetProperty(ExpectedValueProperty).GetDecimal().Should().Be(55m, "0.2 * 300 - 5");
        highValueItem.GetProperty(ClvSegmentProperty).GetString().Should().Be(ClvSegmentNames.HighValueActive);
        highValueItem.GetProperty(ClvValueProperty).GetDecimal().Should().Be(300m);

        using var marketerClient = CrmApi.Client(_factory, marketer.AccessToken);
        var marketerPage = await AuthTestClient.ReadJsonAsync(
            await marketerClient.GetAsync($"{InsightsRoutes.Priority}?limit=20", token),
            token);
        marketerPage.GetProperty(CurrencyProperty).GetString().Should().Be(OrganizationDefaults.Currency);
        marketerPage.GetProperty(ItemsProperty).EnumerateArray().Should().HaveCount(3)
            .And.OnlyContain(item => item.GetProperty(ValueProperty).ValueKind == JsonValueKind.Number
                && item.GetProperty(ExpectedValueProperty).ValueKind == JsonValueKind.Number
                && item.GetProperty(ClvValueProperty).ValueKind == JsonValueKind.Number);

        using var representativeClient = CrmApi.Client(_factory, representative.AccessToken);
        var representativePage = await AuthTestClient.ReadJsonAsync(
            await representativeClient.GetAsync($"{InsightsRoutes.Priority}?limit=20", token),
            token);
        representativePage.GetProperty(CurrencyProperty).ValueKind.Should().Be(JsonValueKind.Null,
            "the currency labels numeric values the rep cannot see");
        var representativeItems = representativePage.GetProperty(ItemsProperty).EnumerateArray().ToList();
        representativeItems.Should().HaveCount(3);
        representativeItems.Should().OnlyContain(item =>
            item.GetProperty(ValueProperty).ValueKind == JsonValueKind.Null
            && item.GetProperty(UpliftValueProperty).ValueKind == JsonValueKind.Null
            && item.GetProperty(ExpectedValueProperty).ValueKind == JsonValueKind.Null
            && item.GetProperty(ClvValueProperty).ValueKind == JsonValueKind.Null
            && item.GetProperty(ClvSegmentProperty).ValueKind == JsonValueKind.String);
        representativeItems.Single(item => item.GetProperty(ContactIdProperty).GetGuid() == contacts[0])
            .GetProperty(ClvSegmentProperty).GetString().Should().Be(ClvSegmentNames.HighValueActive);
    }

    [Fact]
    public async Task CompletedClvRun_QueuesAndRebuildsPriorityList_WithClvValues()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var representative = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.SalesRepRoleId, token);
        await EnableMlAsync(admin, token);
        await SyncModelsAsync(token);

        var expected = new (decimal Clv, decimal PAlive)[]
        {
            (300m, 0.9m),
            (200m, 0.2m),
        };
        var contacts = new List<Guid>();
        foreach (var entry in expected)
        {
            var contactId = await CreateContactAsync(admin, $"ClvRebuild{contacts.Count}", representative.UserId, token);
            await InsertOrderAsync(owner.OrganizationId, contactId, token);
            _scoring.ClvScores[contactId.ToString("D")] = (entry.Clv, entry.PAlive);
            contacts.Add(contactId);
        }

        await RunJobAsync(owner.OrganizationId, await StartRunAsync(admin, UpliftKind, token), token);
        await OutboxDelivery.DeliverDueAsync<InsightsDbContext>(_factory.Services, token);
        await RunRebuildJobAsync(owner.OrganizationId, token);

        var initial = await ReadPriorityItemsAsync(admin, token);
        initial.Should().HaveCount(contacts.Count);
        initial.Should().OnlyContain(item => item.GetProperty(ClvValueProperty).ValueKind == JsonValueKind.Null,
            "no CLV run has completed yet");

        var jobsBeforeClv = _jobs.Created.Count;
        await RunJobAsync(owner.OrganizationId, await StartRunAsync(admin, ClvKind, token), token);
        await OutboxDelivery.DeliverDueAsync<InsightsDbContext>(_factory.Services, token);
        _jobs.Created.Skip(jobsBeforeClv).Should().Contain(job => job.Type == typeof(InsightsPriorityRebuildJob),
            "a completed CLV scoring run queues a priority rebuild");

        await RunRebuildJobAsync(owner.OrganizationId, token);

        var rebuilt = await ReadPriorityItemsAsync(admin, token);
        rebuilt.Should().HaveCount(contacts.Count);
        rebuilt.Should().OnlyContain(item => item.GetProperty(ClvValueProperty).ValueKind == JsonValueKind.Number);
        foreach (var (contactId, index) in contacts.Select((contactId, index) => (contactId, index)))
        {
            rebuilt.Single(item => item.GetProperty(ContactIdProperty).GetGuid() == contactId)
                .GetProperty(ClvValueProperty).GetDecimal().Should().Be(expected[index].Clv);
        }
    }

    private static async Task<List<JsonElement>> ReadPriorityItemsAsync(HttpClient admin, CancellationToken cancellationToken)
    {
        var response = await admin.GetAsync($"{InsightsRoutes.Priority}?limit=20", cancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await AuthTestClient.ReadJsonAsync(response, cancellationToken))
            .GetProperty(ItemsProperty).EnumerateArray()
            .Select(item => item.Clone())
            .ToList();
    }

    private async Task RunRebuildJobAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<InsightsPriorityRebuildJob>().ExecuteAsync(organizationId, cancellationToken);
    }

    private async Task<string?> ReadLatestScoreSegmentAsync(Guid organizationId, Guid contactId, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT payload->>'segment' FROM insights.latest_scores WHERE organization_id = @org AND contact_id = @contact AND score_kind = 'clv'",
            connection);
        command.Parameters.AddWithValue("org", organizationId);
        command.Parameters.AddWithValue("contact", contactId);
        return (string?)(await command.ExecuteScalarAsync(cancellationToken));
    }

    private async Task<uint> ReadMlVersionAsync(HttpClient admin, CancellationToken cancellationToken)
    {
        var settings = await AuthTestClient.ReadJsonAsync(await admin.GetAsync(InsightsRoutes.MlSettings, cancellationToken), cancellationToken);
        return settings.GetProperty(VersionProperty).GetUInt32();
    }

    private async Task EnableMlAsync(HttpClient admin, CancellationToken cancellationToken)
    {
        var response = await admin.PutAsJsonAsync(InsightsRoutes.MlSettings, new { mlEnabled = true, version = 0 }, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    private async Task SyncModelsAsync(CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ScoringModelsSyncJob>().ExecuteAsync(null, cancellationToken);
    }

    private static async Task<Guid> StartRunAsync(HttpClient admin, string kind, CancellationToken cancellationToken)
    {
        var response = await admin.PostAsJsonAsync(InsightsRoutes.ScoringRuns, new { kind }, cancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        return (await AuthTestClient.ReadJsonAsync(response, cancellationToken)).GetProperty("id").GetGuid();
    }

    private async Task RunJobAsync(Guid organizationId, Guid runId, CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<RunScoringJob>().ExecuteAsync(organizationId, runId, cancellationToken);
    }

    private async Task RunDailyJobAsync(Guid organizationId, CancellationToken cancellationToken)
    {
        var day = DateOnly.FromDateTime(_factory.Clock.GetUtcNow().UtcDateTime).ToString(InsightsLimits.DayFormat, CultureInfo.InvariantCulture);
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<InsightsOrganizationDailyJob>().ExecuteAsync(organizationId, day, cancellationToken);
    }

    private static async Task<Guid> CreateContactAsync(HttpClient admin, string name, Guid? ownerUserId, CancellationToken cancellationToken)
    {
        var created = await CrmApi.CreateContactAsync(
            admin,
            new ContactBody(name, "Contact", null, null, null, DefaultCountry, null, null, ownerUserId, null),
            cancellationToken);
        return created.GetProperty("id").GetGuid();
    }

    private async Task InsertOrderAsync(Guid organizationId, Guid contactId, CancellationToken cancellationToken)
    {
        var orderedAt = _factory.Clock.GetUtcNow() - ThirtyDays;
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
        command.Parameters.AddWithValue("reference", $"clv-{Guid.NewGuid():N}");
        command.Parameters.AddWithValue("ordered", orderedAt);
        command.Parameters.AddWithValue("amount", OrderAmount);
        command.Parameters.AddWithValue("currency", Parley.Crm.Contracts.DemoSeed.CrmDemoContract.DemoCurrency);
        command.Parameters.AddWithValue("source", Parley.Crm.Domain.Orders.OrderSources.Manual);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
