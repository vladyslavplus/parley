using System.Net;
using System.Text.Json;
using AwesomeAssertions;
using Hangfire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Parley.Api.Controllers.Campaigns;
using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Domain.Campaigns;
using Parley.Campaigns.Domain.Recipients;
using Parley.Campaigns.Domain.Sends;
using Parley.Campaigns.Features.Campaigns.Dispatch.Claims;
using Parley.Campaigns.Features.Campaigns.Dispatch.Job;
using Parley.Campaigns.Sending.Mail;
using Parley.Identity.Authorization.Seed;
using Parley.Insights.Contracts.Scores;
using Parley.IntegrationTests.Campaigns.Send.Support;
using Parley.IntegrationTests.Crm.Support;
using Parley.IntegrationTests.Identity.Support;
using Parley.IntegrationTests.Infrastructure.Auth;
using Parley.IntegrationTests.Infrastructure.Fixtures;
using Parley.IntegrationTests.Infrastructure.Hosting;
using Parley.SharedKernel.Tenancy.Abstractions;
using Xunit;

namespace Parley.IntegrationTests.Campaigns.Lifecycle;

/// <summary>
/// Pausing and resuming a sending campaign. The pause endpoint guards its state and permission; a pause committed while
/// a batch is in flight stops the runner before the next mail, releases the unsubmitted claims, and resuming sends the
/// remaining recipients exactly once and completes the campaign.
/// </summary>
public sealed class CampaignPauseResumeTests(PostgresFixture postgres, MailpitFixture mailpit) : IAsyncLifetime
{
    private const int HoldoutShareBps = 1000;

    private const int ContactCount = 8;

    private const int MinimumHoldout = 1;

    private const int MinimumTreatment = 3;

    private const string StatusProperty = "status";

    private const string PausedAtProperty = "pausedAt";

    private const string StartedAtProperty = "startedAt";

    private const string ProblemCodeProperty = "code";

    private const string PauseCampaignSql = """
        UPDATE campaigns.campaigns
        SET status = 'paused', paused_at = now(), updated_at = now()
        WHERE id = @campaign AND status = 'sending'
        """;

    private const string SetAttemptCountSql = "UPDATE campaigns.send_records SET attempt_count = @attempts WHERE id = @send";

    private const string LeaseClearedSql = "SELECT lease_expires_at IS NULL FROM campaigns.send_records WHERE id = @send";

    private IdentityApiFactory _factory = null!;

    private RecordingCampaignMailSender _sender = null!;

    private RecordingBackgroundJobClient _jobs = null!;

    private string _connectionString = null!;

    public async ValueTask InitializeAsync()
    {
        await postgres.ResetDataAsync(TestContext.Current.CancellationToken);
        _connectionString = postgres.ConnectionString;
        _sender = new RecordingCampaignMailSender();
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
    public async Task PauseInFlight_StopsTheRunner_ReleasesClaims_AndResumeCompletesWithoutDuplicates()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var templateId = await CampaignSendHarness.CreateTemplateAsync(admin, token);
        for (var index = 0; index < ContactCount; index++)
        {
            await CrmApi.CreateContactAsync(admin, CampaignSendHarness.ContactAt($"pause{index}"), token);
        }

        var campaignId = await CampaignSendHarness.CreateCampaignAsync(admin, templateId, HoldoutShareBps, CampaignTargetingModes.All, null, token);
        await CampaignSendHarness.PrepareAsync(_factory, admin, owner.OrganizationId, campaignId, token, MinimumHoldout, MinimumTreatment);
        var treatmentCount = (await CampaignSendHarness.ReadRecipientsAsync(_connectionString, campaignId, token))
            .Count(row => row.Arm == HoldoutArms.Treatment);
        treatmentCount.Should().BeGreaterThanOrEqualTo(MinimumTreatment);

        var started = await CampaignSendHarness.StartAsync(admin, campaignId, "pause-start", token);
        started.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var startedView = await AuthTestClient.ReadJsonAsync(started, token);
        var originalStartedAt = startedView.GetProperty(StartedAtProperty).GetDateTimeOffset();

        // The first mail pauses the campaign right as it is handed to the server. The mail in flight finishes, and the
        // runner must stop before touching any remaining claim.
        var paused = false;
        _sender.Behavior = (_, _) =>
        {
            if (!paused)
            {
                paused = true;
                PauseInFlight(campaignId);
            }

            return CampaignMailOutcome.Accepted;
        };

        await CampaignSendHarness.RunSendJobAsync(_factory, owner.OrganizationId, campaignId, token);

        var pausedView = await ReadCampaignAsync(admin, campaignId, token);
        pausedView.GetProperty(StatusProperty).GetString().Should().Be(CampaignStatuses.Paused);
        pausedView.GetProperty(PausedAtProperty).ValueKind.Should().NotBe(JsonValueKind.Null);
        pausedView.GetProperty(StartedAtProperty).GetDateTimeOffset().Should().Be(originalStartedAt);
        (await CampaignSendHarness.ReadCampaignStatusAsync(_connectionString, campaignId, token)).Should().Be(CampaignStatuses.Paused);
        _sender.Calls.Should().ContainSingle("the runner stops after the in-flight message");
        var pausedRows = await CampaignSendHarness.ReadSendRowsAsync(_connectionString, campaignId, token);
        pausedRows.Should().ContainSingle(row => row.Status == SendStatuses.Sent && row.Attempts == 1, "the unsubmitted first-attempt claims are deleted");

        var resume = await ResumeAsync(admin, campaignId, token);
        resume.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var resumedView = await AuthTestClient.ReadJsonAsync(resume, token);
        resumedView.GetProperty(StatusProperty).GetString().Should().Be(CampaignStatuses.Sending);
        resumedView.GetProperty(PausedAtProperty).ValueKind.Should().Be(JsonValueKind.Null);
        resumedView.GetProperty(StartedAtProperty).GetDateTimeOffset().Should().Be(originalStartedAt, "resuming keeps the original start instant");
        _jobs.Created.Should().Contain(job => job.Type == typeof(CampaignSendJob) && job.Args.Contains(campaignId), "resume queues the send job again");

        _sender.Behavior = static (_, _) => CampaignMailOutcome.Accepted;
        await CampaignSendHarness.RunSendJobAsync(_factory, owner.OrganizationId, campaignId, token);

        var rows = await CampaignSendHarness.ReadSendRowsAsync(_connectionString, campaignId, token);
        rows.Should().HaveCount(treatmentCount);
        rows.Should().OnlyContain(row => row.Status == SendStatuses.Sent && row.Attempts == 1);
        _sender.Calls.Should().HaveCount(treatmentCount);
        _sender.Calls.Select(message => message.MessageId).Should().OnlyHaveUniqueItems("the in-flight message is never sent twice");
        (await CampaignSendHarness.ReadCampaignStatusAsync(_connectionString, campaignId, token)).Should().Be(CampaignStatuses.Completed);
    }

    [Fact]
    public async Task PauseAndResumeEndpoints_GuardStateAndPermission_AndPreserveStartedAt()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var templateId = await CampaignSendHarness.CreateTemplateAsync(admin, token);
        for (var index = 0; index < ContactCount; index++)
        {
            await CrmApi.CreateContactAsync(admin, CampaignSendHarness.ContactAt($"endpoint{index}"), token);
        }

        var campaignId = await CampaignSendHarness.CreateCampaignAsync(admin, templateId, HoldoutShareBps, CampaignTargetingModes.All, null, token);
        await CampaignSendHarness.PrepareAsync(_factory, admin, owner.OrganizationId, campaignId, token, MinimumHoldout, MinimumTreatment);
        var started = await CampaignSendHarness.StartAsync(admin, campaignId, "endpoint-start", token);
        started.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var originalStartedAt = (await AuthTestClient.ReadJsonAsync(started, token)).GetProperty(StartedAtProperty).GetDateTimeOffset();

        var viewer = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.ViewerRoleId, token);
        using var viewerClient = CrmApi.Client(_factory, viewer.AccessToken);
        var viewerPause = await PauseAsync(viewerClient, campaignId, token);
        viewerPause.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var viewerResume = await ResumeAsync(viewerClient, campaignId, token);
        viewerResume.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var pause = await PauseAsync(admin, campaignId, token);
        pause.StatusCode.Should().Be(HttpStatusCode.OK);
        var pausedView = await AuthTestClient.ReadJsonAsync(pause, token);
        pausedView.GetProperty(StatusProperty).GetString().Should().Be(CampaignStatuses.Paused);
        pausedView.GetProperty(PausedAtProperty).ValueKind.Should().NotBe(JsonValueKind.Null);

        var pauseAgain = await PauseAsync(admin, campaignId, token);
        pauseAgain.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await AuthTestClient.ReadJsonAsync(pauseAgain, token)).GetProperty(ProblemCodeProperty).GetString()
            .Should().Be(CampaignsErrorCodes.CampaignInvalidState);
        var cancelPaused = await admin.PostAsync(IdentityApi.Route(CampaignsRoutes.CampaignCancel, campaignId), null, token);
        cancelPaused.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var jobsBeforeResume = _jobs.Created.Count(job => job.Type == typeof(CampaignSendJob) && job.Args.Contains(campaignId));
        var resume = await ResumeAsync(admin, campaignId, token);
        resume.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var resumedView = await AuthTestClient.ReadJsonAsync(resume, token);
        resumedView.GetProperty(StatusProperty).GetString().Should().Be(CampaignStatuses.Sending);
        resumedView.GetProperty(PausedAtProperty).ValueKind.Should().Be(JsonValueKind.Null);
        resumedView.GetProperty(StartedAtProperty).GetDateTimeOffset().Should().Be(originalStartedAt);
        _jobs.Created.Count(job => job.Type == typeof(CampaignSendJob) && job.Args.Contains(campaignId))
            .Should().Be(jobsBeforeResume + 1);

        var resumeAgain = await ResumeAsync(admin, campaignId, token);
        resumeAgain.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task ReleaseUnsubmittedClaims_DeletesFirstAttempt_AndRestoresARetryAttempt()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var templateId = await CampaignSendHarness.CreateTemplateAsync(admin, token);
        for (var index = 0; index < ContactCount; index++)
        {
            await CrmApi.CreateContactAsync(admin, CampaignSendHarness.ContactAt($"release{index}"), token);
        }

        var campaignId = await CampaignSendHarness.CreateCampaignAsync(admin, templateId, HoldoutShareBps, CampaignTargetingModes.All, null, token);
        await CampaignSendHarness.PrepareAsync(_factory, admin, owner.OrganizationId, campaignId, token, MinimumHoldout, MinimumTreatment);
        (await CampaignSendHarness.StartAsync(admin, campaignId, "release-start", token)).StatusCode.Should().Be(HttpStatusCode.Accepted);

        ClaimedSend first = null!;
        ClaimedSend retry = null!;
        using (var scope = _factory.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().Set(owner.OrganizationId);
            var claimer = scope.ServiceProvider.GetRequiredService<CampaignSendClaimer>();
            var batch = await claimer.ClaimBatchAsync(campaignId, token);
            batch.Sendable.Should().HaveCountGreaterThanOrEqualTo(2);
            first = batch.Sendable[0];
            retry = batch.Sendable[1];
            await ExecuteSendSqlAsync(SetAttemptCountSql, retry.SendId, token, attempts: 2);
            await claimer.ReleaseUnsubmittedClaimsAsync(campaignId, [first.SendId, retry.SendId], token);
        }

        var rows = await CampaignSendHarness.ReadSendRowsAsync(_connectionString, campaignId, token);
        rows.Should().NotContain(row => row.ContactId == first.ContactId, "a first-attempt claim is deleted so the recipient is claimed fresh");
        rows.Should().ContainSingle(row => row.ContactId == retry.ContactId && row.Status == SendStatuses.RetryableFailed && row.Attempts == 1,
            "a retry claim returns to the retry pool without losing its attempt");
        (await ReadLeaseClearedAsync(retry.SendId, token)).Should().BeTrue();
    }

    private void PauseInFlight(Guid campaignId)
    {
        using var connection = new NpgsqlConnection(_connectionString);
        connection.Open();
        using var command = new NpgsqlCommand(PauseCampaignSql, connection);
        command.Parameters.AddWithValue("campaign", campaignId);
        command.ExecuteNonQuery().Should().Be(1);
    }

    private static Task<HttpResponseMessage> PauseAsync(HttpClient client, Guid campaignId, CancellationToken cancellationToken) =>
        client.PostAsync(IdentityApi.Route(CampaignsRoutes.CampaignPause, campaignId), null, cancellationToken);

    private static Task<HttpResponseMessage> ResumeAsync(HttpClient client, Guid campaignId, CancellationToken cancellationToken) =>
        client.PostAsync(IdentityApi.Route(CampaignsRoutes.CampaignResume, campaignId), null, cancellationToken);

    private static async Task<JsonElement> ReadCampaignAsync(HttpClient client, Guid campaignId, CancellationToken cancellationToken)
    {
        var response = await client.GetAsync(IdentityApi.Route(CampaignsRoutes.CampaignById, campaignId), cancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return await AuthTestClient.ReadJsonAsync(response, cancellationToken);
    }

    private async Task ExecuteSendSqlAsync(string sql, Guid sendId, CancellationToken cancellationToken, int attempts = 1)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("send", sendId);
        command.Parameters.AddWithValue("attempts", attempts);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<bool> ReadLeaseClearedAsync(Guid sendId, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(LeaseClearedSql, connection);
        command.Parameters.AddWithValue("send", sendId);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }
}
