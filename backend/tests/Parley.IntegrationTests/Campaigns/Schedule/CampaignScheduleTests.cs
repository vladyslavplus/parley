using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Hangfire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Parley.Api.Controllers.Campaigns;
using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Domain.Campaigns;
using Parley.Campaigns.Features.Campaigns.Dispatch.Job;
using Parley.Campaigns.Features.Campaigns.Schedule;
using Parley.Campaigns.Options;
using Parley.Identity.Authorization.Seed;
using Parley.Insights.Contracts.Scores;
using Parley.IntegrationTests.Campaigns.Send.Support;
using Parley.IntegrationTests.Crm.Support;
using Parley.IntegrationTests.Identity.Support;
using Parley.IntegrationTests.Infrastructure.Auth;
using Parley.IntegrationTests.Infrastructure.Fixtures;
using Parley.IntegrationTests.Infrastructure.Hosting;
using Xunit;

namespace Parley.IntegrationTests.Campaigns.Schedule;

/// <summary>
/// Scheduling and scheduled delivery: the schedule endpoint validates the instant and state, and the sweep starts each
/// due ready campaign once, writes its start actor and queues its send job while ignoring future, cancelled and non-ready
/// campaigns.
/// </summary>
public sealed class CampaignScheduleTests(PostgresFixture postgres, MailpitFixture mailpit) : IAsyncLifetime
{
    private const int HoldoutShareBps = 1000;

    private const int ContactCount = 4;

    private const string StatusProperty = "status";

    private const string ScheduledAtProperty = "scheduledAt";

    private const string PausedAtProperty = "pausedAt";

    private const string StartedAtProperty = "startedAt";

    private const string CompletedAtProperty = "completedAt";

    private const string ProblemCodeProperty = "code";

    private const string SelectScheduledBySql = "SELECT scheduled_by FROM campaigns.campaigns WHERE id = @campaign";

    private const string SelectStartedBySql = "SELECT started_by FROM campaigns.campaigns WHERE id = @campaign";

    private const string SetDraftScheduledAtSql = "UPDATE campaigns.campaigns SET scheduled_at = @at WHERE id = @campaign";

    private IdentityApiFactory _factory = null!;

    private RecordingBackgroundJobClient _jobs = null!;

    private string _connectionString = null!;

    public async ValueTask InitializeAsync()
    {
        await postgres.ResetDataAsync(TestContext.Current.CancellationToken);
        _connectionString = postgres.ConnectionString;
        _factory = new IdentityApiFactory(
            postgres,
            mailpit,
            extraServices: services =>
            {
                services.RemoveAll<IScoreReader>();
                services.AddSingleton<IScoreReader, StubScoreReader>();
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
    public async Task ScheduleEndpoint_ValidatesUpdatesAndClears_AndSweepStartsDueCampaignsIdempotently()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var templateId = await CampaignSendHarness.CreateTemplateAsync(admin, token);
        for (var index = 0; index < ContactCount; index++)
        {
            await CrmApi.CreateContactAsync(admin, CampaignSendHarness.ContactAt($"schedule{index}"), token);
        }

        var now = _factory.Clock.GetUtcNow();
        var dueCampaignId = await CreatePreparedCampaignAsync(admin, owner.OrganizationId, templateId, token);
        var futureCampaignId = await CreatePreparedCampaignAsync(admin, owner.OrganizationId, templateId, token);
        var cancelledCampaignId = await CreatePreparedCampaignAsync(admin, owner.OrganizationId, templateId, token);
        var draftCampaignId = await CreateDraftCampaignAsync(admin, templateId, token);

        // Set, update and clear the schedule of a ready campaign.
        var firstPlan = now.AddHours(1);
        var scheduled = await ScheduleAsync(admin, dueCampaignId, firstPlan, token);
        scheduled.StatusCode.Should().Be(HttpStatusCode.OK);
        var scheduledView = await AuthTestClient.ReadJsonAsync(scheduled, token);
        scheduledView.GetProperty(StatusProperty).GetString().Should().Be(CampaignStatuses.Ready);
        scheduledView.GetProperty(ScheduledAtProperty).GetDateTimeOffset().Should().BeCloseTo(firstPlan, TimeSpan.FromSeconds(1));
        (await ReadNullableGuidAsync(SelectScheduledBySql, dueCampaignId, token)).Should().Be(owner.UserId);

        var secondPlan = now.AddHours(3);
        var updated = await ScheduleAsync(admin, dueCampaignId, secondPlan, token);
        updated.StatusCode.Should().Be(HttpStatusCode.OK);
        (await AuthTestClient.ReadJsonAsync(updated, token)).GetProperty(ScheduledAtProperty).GetDateTimeOffset()
            .Should().BeCloseTo(secondPlan, TimeSpan.FromSeconds(1));

        var cleared = await ScheduleAsync(admin, dueCampaignId, null, token);
        cleared.StatusCode.Should().Be(HttpStatusCode.OK);
        (await AuthTestClient.ReadJsonAsync(cleared, token)).GetProperty(ScheduledAtProperty).ValueKind.Should().Be(JsonValueKind.Null);
        (await ReadNullableGuidAsync(SelectScheduledBySql, dueCampaignId, token)).Should().BeNull();

        // Validation of the planned instant and the ready state.
        var past = await ScheduleAsync(admin, dueCampaignId, now.AddMinutes(-1), token);
        past.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await AuthTestClient.ReadJsonAsync(past, token)).GetProperty(ProblemCodeProperty).GetString()
            .Should().Be(CampaignsErrorCodes.CampaignScheduledAtInPast);

        var tooFar = await ScheduleAsync(admin, dueCampaignId, now.Add(CampaignsScheduleOptions.DefaultMaxLeadTime).AddDays(1), token);
        tooFar.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await AuthTestClient.ReadJsonAsync(tooFar, token)).GetProperty(ProblemCodeProperty).GetString()
            .Should().Be(CampaignsErrorCodes.CampaignScheduledAtTooFar);

        var draftSchedule = await ScheduleAsync(admin, draftCampaignId, now.AddHours(1), token);
        draftSchedule.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await AuthTestClient.ReadJsonAsync(draftSchedule, token)).GetProperty(ProblemCodeProperty).GetString()
            .Should().Be(CampaignsErrorCodes.CampaignInvalidState);

        var missing = await ScheduleAsync(admin, Guid.CreateVersion7(), now.AddHours(1), token);
        missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuthTestClient.ReadJsonAsync(missing, token)).GetProperty(ProblemCodeProperty).GetString()
            .Should().Be(CampaignsErrorCodes.CampaignNotFound);

        var viewer = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.ViewerRoleId, token);
        using var viewerClient = CrmApi.Client(_factory, viewer.AccessToken);
        (await ScheduleAsync(viewerClient, dueCampaignId, now.AddHours(1), token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Arrange due, future, cancelled and non-ready campaigns, then advance past the due instant.
        var duePlan = now.AddHours(1);
        (await ScheduleAsync(admin, dueCampaignId, duePlan, token)).StatusCode.Should().Be(HttpStatusCode.OK);
        var futurePlan = now.AddHours(5);
        (await ScheduleAsync(admin, futureCampaignId, futurePlan, token)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await ScheduleAsync(admin, cancelledCampaignId, duePlan, token)).StatusCode.Should().Be(HttpStatusCode.OK);
        var cancelled = await admin.PostAsync(IdentityApi.Route(CampaignsRoutes.CampaignCancel, cancelledCampaignId), null, token);
        cancelled.StatusCode.Should().Be(HttpStatusCode.OK);
        await ExecuteWithTimestampAsync(SetDraftScheduledAtSql, draftCampaignId, now.AddHours(-1).UtcDateTime, token);

        var sendJobsBefore = _jobs.Created.Count(job => job.Type == typeof(CampaignSendJob));
        _factory.Clock.Advance(TimeSpan.FromHours(2));
        var sweepTime = _factory.Clock.GetUtcNow();
        await RunScheduleSweepAsync(token);

        var startedView = await ReadCampaignAsync(admin, dueCampaignId, token);
        startedView.GetProperty(StatusProperty).GetString().Should().Be(CampaignStatuses.Sending);
        startedView.GetProperty(StartedAtProperty).GetDateTimeOffset().Should().BeCloseTo(sweepTime, TimeSpan.FromSeconds(1));
        startedView.GetProperty(ScheduledAtProperty).ValueKind.Should().Be(JsonValueKind.Null);
        startedView.GetProperty(PausedAtProperty).ValueKind.Should().Be(JsonValueKind.Null);
        startedView.GetProperty(CompletedAtProperty).ValueKind.Should().Be(JsonValueKind.Null);
        (await ReadNullableGuidAsync(SelectStartedBySql, dueCampaignId, token)).Should().Be(owner.UserId);
        (await ReadNullableGuidAsync(SelectScheduledBySql, dueCampaignId, token)).Should().BeNull();

        var sweepJobs = _jobs.Created.Where(job => job.Type == typeof(CampaignSendJob)).Skip(sendJobsBefore).ToList();
        sweepJobs.Should().ContainSingle("only the due ready campaign is started");
        sweepJobs[0].Args.Should().Contain(dueCampaignId);

        var futureView = await ReadCampaignAsync(admin, futureCampaignId, token);
        futureView.GetProperty(StatusProperty).GetString().Should().Be(CampaignStatuses.Ready);
        futureView.GetProperty(StartedAtProperty).ValueKind.Should().Be(JsonValueKind.Null);
        var cancelledView = await ReadCampaignAsync(admin, cancelledCampaignId, token);
        cancelledView.GetProperty(StatusProperty).GetString().Should().Be(CampaignStatuses.Cancelled);
        cancelledView.GetProperty(ScheduledAtProperty).ValueKind.Should().Be(JsonValueKind.Null);
        var draftView = await ReadCampaignAsync(admin, draftCampaignId, token);
        draftView.GetProperty(StatusProperty).GetString().Should().Be(CampaignStatuses.Draft);

        // A repeated sweep starts nothing again and queues no second send job.
        var sendJobsAfterFirstSweep = _jobs.Created.Count(job => job.Type == typeof(CampaignSendJob));
        await RunScheduleSweepAsync(token);
        _jobs.Created.Count(job => job.Type == typeof(CampaignSendJob)).Should().Be(sendJobsAfterFirstSweep);
        var stillStartedView = await ReadCampaignAsync(admin, dueCampaignId, token);
        stillStartedView.GetProperty(StatusProperty).GetString().Should().Be(CampaignStatuses.Sending);
        stillStartedView.GetProperty(StartedAtProperty).GetDateTimeOffset().Should().Be(startedView.GetProperty(StartedAtProperty).GetDateTimeOffset());
    }

    private async Task<Guid> CreatePreparedCampaignAsync(
        HttpClient admin,
        Guid organizationId,
        Guid templateId,
        CancellationToken cancellationToken)
    {
        var campaignId = await CampaignSendHarness.CreateCampaignAsync(admin, templateId, HoldoutShareBps, CampaignTargetingModes.All, null, cancellationToken);
        await CampaignSendHarness.PrepareAsync(_factory, admin, organizationId, campaignId, cancellationToken);
        return campaignId;
    }

    private static async Task<Guid> CreateDraftCampaignAsync(HttpClient admin, Guid templateId, CancellationToken cancellationToken)
    {
        var response = await admin.PostAsJsonAsync(
            CampaignsRoutes.Campaigns,
            new { name = "Draft schedule source", templateId, holdoutShareBps = HoldoutShareBps, targetingMode = CampaignTargetingModes.All },
            cancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await AuthTestClient.ReadJsonAsync(response, cancellationToken)).GetProperty("id").GetGuid();
    }

    private async Task RunScheduleSweepAsync(CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<CampaignScheduleSweepJob>().ExecuteAsync(null, cancellationToken);
    }

    private static Task<HttpResponseMessage> ScheduleAsync(
        HttpClient client,
        Guid campaignId,
        DateTimeOffset? scheduledAt,
        CancellationToken cancellationToken) =>
        client.PutAsJsonAsync(
            IdentityApi.Route(CampaignsRoutes.CampaignSchedule, campaignId),
            new { scheduledAt },
            cancellationToken);

    private static async Task<JsonElement> ReadCampaignAsync(HttpClient client, Guid campaignId, CancellationToken cancellationToken)
    {
        var response = await client.GetAsync(IdentityApi.Route(CampaignsRoutes.CampaignById, campaignId), cancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return await AuthTestClient.ReadJsonAsync(response, cancellationToken);
    }

    private async Task<Guid?> ReadNullableGuidAsync(string sql, Guid campaignId, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("campaign", campaignId);
        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is DBNull or null ? null : (Guid)value;
    }

    private async Task ExecuteWithTimestampAsync(string sql, Guid campaignId, DateTime at, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("campaign", campaignId);
        command.Parameters.AddWithValue("at", at);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
