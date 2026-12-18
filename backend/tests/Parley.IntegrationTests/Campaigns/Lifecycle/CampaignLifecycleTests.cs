using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Parley.Api.Controllers.Campaigns;
using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Domain.Campaigns;
using Parley.Campaigns.Sending.Mail;
using Parley.Campaigns.Shared;
using Parley.Identity.Authorization.Seed;
using Parley.Identity.Contracts.Authorization;
using Parley.Insights.Contracts.Scores;
using Parley.IntegrationTests.Access.Support;
using Parley.IntegrationTests.Campaigns.Send.Support;
using Parley.IntegrationTests.Crm.Support;
using Parley.IntegrationTests.Identity.Support;
using Parley.IntegrationTests.Infrastructure.Auth;
using Parley.IntegrationTests.Infrastructure.Fixtures;
using Parley.IntegrationTests.Infrastructure.Hosting;
using Parley.SharedKernel.Errors;
using Xunit;

namespace Parley.IntegrationTests.Campaigns.Lifecycle;

/// <summary>
/// Campaign lifecycle actions end to end: cancel and delete draft enforce their state guards, clear the schedule and
/// respect permissions and tenant isolation; copy works from every status, resets the lifecycle and validates the
/// referenced template, segment and targeting permission.
/// </summary>
public sealed class CampaignLifecycleTests(PostgresFixture postgres, MailpitFixture mailpit) : IAsyncLifetime
{
    private const int HoldoutShareBps = 1000;

    private const int CustomHoldoutShareBps = 2500;

    private const int ContactCount = 4;

    private const int MinimumHoldout = 1;

    private const int MinimumTreatment = 1;

    private const string IdProperty = "id";

    private const string NameProperty = "name";

    private const string StatusProperty = "status";

    private const string SourceProperty = "source";

    private const string TemplateIdProperty = "templateId";

    private const string SegmentIdProperty = "segmentId";

    private const string HoldoutShareProperty = "holdoutShareBps";

    private const string HoldoutSeedProperty = "holdoutSeed";

    private const string AudienceFrozenAtProperty = "audienceFrozenAt";

    private const string ScheduledAtProperty = "scheduledAt";

    private const string PausedAtProperty = "pausedAt";

    private const string StartedAtProperty = "startedAt";

    private const string CompletedAtProperty = "completedAt";

    private const string ProblemCodeProperty = "code";

    private const string CopyNameSuffix = " (Copy)";

    private const string CampaignManagerRoleCode = "campaigns-manager";

    private const string SelectScheduledBySql = "SELECT scheduled_by FROM campaigns.campaigns WHERE id = @campaign";

    private const string CompleteCampaignSql = "UPDATE campaigns.campaigns SET status = 'completed', completed_at = now() WHERE id = @campaign";

    private const string MarkDemoSeedSql = "UPDATE campaigns.campaigns SET source = 'demo_seed' WHERE id = @campaign";

    private IdentityApiFactory _factory = null!;

    private RecordingCampaignMailSender _sender = null!;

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
            });
    }

    public ValueTask DisposeAsync()
    {
        _factory.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task CancelAndDelete_EnforceStateGuards_AndRespectPermissionsAndTenants()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var templateId = await CampaignSendHarness.CreateTemplateAsync(admin, token);
        for (var index = 0; index < ContactCount; index++)
        {
            await CrmApi.CreateContactAsync(admin, CampaignSendHarness.ContactAt($"lifecycle{index}"), token);
        }

        // Cancel: a draft becomes cancelled and stays unchangeable afterwards.
        var draftId = await CreateCampaignAsync(admin, "Draft to cancel", templateId, token);
        var cancelledDraft = await CancelAsync(admin, draftId, token);
        cancelledDraft.StatusCode.Should().Be(HttpStatusCode.OK);
        var cancelledView = await AuthTestClient.ReadJsonAsync(cancelledDraft, token);
        cancelledView.GetProperty(StatusProperty).GetString().Should().Be(CampaignStatuses.Cancelled);
        cancelledView.GetProperty(ScheduledAtProperty).ValueKind.Should().Be(JsonValueKind.Null);

        var cancelAgain = await CancelAsync(admin, draftId, token);
        cancelAgain.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await AuthTestClient.ReadJsonAsync(cancelAgain, token)).GetProperty(ProblemCodeProperty).GetString()
            .Should().Be(CampaignsErrorCodes.CampaignInvalidState);

        // Delete: only a never-frozen draft is deleted; afterwards the campaign is gone.
        var deletableId = await CreateCampaignAsync(admin, "Draft to delete", templateId, token);
        var deleted = await admin.DeleteAsync(IdentityApi.Route(CampaignsRoutes.CampaignById, deletableId), token);
        deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var readDeleted = await admin.GetAsync(IdentityApi.Route(CampaignsRoutes.CampaignById, deletableId), token);
        readDeleted.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuthTestClient.ReadJsonAsync(readDeleted, token)).GetProperty(ProblemCodeProperty).GetString()
            .Should().Be(CampaignsErrorCodes.CampaignNotFound);

        // A ready campaign can be cancelled and its planned send is cleared; it cannot be deleted as a draft.
        var readyId = await CreateCampaignAsync(admin, "Ready to cancel", templateId, token);
        await CampaignSendHarness.PrepareAsync(_factory, admin, owner.OrganizationId, readyId, token);
        var scheduled = await ScheduleAsync(admin, readyId, _factory.Clock.GetUtcNow().AddHours(2), token);
        scheduled.StatusCode.Should().Be(HttpStatusCode.OK);

        var cancelledReady = await CancelAsync(admin, readyId, token);
        cancelledReady.StatusCode.Should().Be(HttpStatusCode.OK);
        var cancelledReadyView = await AuthTestClient.ReadJsonAsync(cancelledReady, token);
        cancelledReadyView.GetProperty(StatusProperty).GetString().Should().Be(CampaignStatuses.Cancelled);
        cancelledReadyView.GetProperty(ScheduledAtProperty).ValueKind.Should().Be(JsonValueKind.Null);
        (await ReadNullableGuidAsync(SelectScheduledBySql, readyId, token)).Should().BeNull("cancel clears the scheduled user");

        var readyToDeleteId = await CreateCampaignAsync(admin, "Ready not deletable", templateId, token);
        await CampaignSendHarness.PrepareAsync(_factory, admin, owner.OrganizationId, readyToDeleteId, token);
        var deleteReady = await admin.DeleteAsync(IdentityApi.Route(CampaignsRoutes.CampaignById, readyToDeleteId), token);
        deleteReady.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await AuthTestClient.ReadJsonAsync(deleteReady, token)).GetProperty(ProblemCodeProperty).GetString()
            .Should().Be(CampaignsErrorCodes.CampaignNotDraft);

        // Sending, paused and completed campaigns cannot be cancelled or deleted.
        var sendingId = await CreateCampaignAsync(admin, "Sending to guard", templateId, token);
        await CampaignSendHarness.PrepareAsync(_factory, admin, owner.OrganizationId, sendingId, token);
        (await CampaignSendHarness.StartAsync(admin, sendingId, "lifecycle-start", token)).StatusCode.Should().Be(HttpStatusCode.Accepted);

        var cancelSending = await CancelAsync(admin, sendingId, token);
        cancelSending.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await AuthTestClient.ReadJsonAsync(cancelSending, token)).GetProperty(ProblemCodeProperty).GetString()
            .Should().Be(CampaignsErrorCodes.CampaignInvalidState);
        var deleteSending = await admin.DeleteAsync(IdentityApi.Route(CampaignsRoutes.CampaignById, sendingId), token);
        deleteSending.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var pause = await PauseAsync(admin, sendingId, token);
        pause.StatusCode.Should().Be(HttpStatusCode.OK);
        var cancelPaused = await CancelAsync(admin, sendingId, token);
        cancelPaused.StatusCode.Should().Be(HttpStatusCode.Conflict);

        await ExecuteSqlAsync(CompleteCampaignSql, sendingId, token);
        var cancelCompleted = await CancelAsync(admin, sendingId, token);
        cancelCompleted.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Permissions: a viewer reads campaigns but cannot manage them.
        var viewer = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.ViewerRoleId, token);
        using var viewerClient = CrmApi.Client(_factory, viewer.AccessToken);
        var untouchableId = await CreateCampaignAsync(admin, "Viewer cannot touch", templateId, token);
        (await CancelAsync(viewerClient, untouchableId, token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewerClient.DeleteAsync(IdentityApi.Route(CampaignsRoutes.CampaignById, untouchableId), token))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var stillDraft = await admin.GetAsync(IdentityApi.Route(CampaignsRoutes.CampaignById, untouchableId), token);
        (await AuthTestClient.ReadJsonAsync(stillDraft, token)).GetProperty(StatusProperty).GetString()
            .Should().Be(CampaignStatuses.Draft);

        // Tenant isolation: another organization sees neither campaign and gets not found on both actions.
        var stranger = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var strangerClient = CrmApi.Client(_factory, stranger.AccessToken);
        (await CancelAsync(strangerClient, untouchableId, token)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await strangerClient.DeleteAsync(IdentityApi.Route(CampaignsRoutes.CampaignById, untouchableId), token))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Copy_CopiesSettingsAcrossStatuses_AndValidatesReferencesAndPermissions()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var templateId = await CampaignSendHarness.CreateTemplateAsync(admin, token);
        var segmentId = await CreateSegmentAsync(admin, "Copy audience", token);
        for (var index = 0; index < ContactCount; index++)
        {
            await CrmApi.CreateContactAsync(admin, CampaignSendHarness.ContactAt($"copy{index}"), token);
        }

        var sourceId = await CreateCampaignAsync(
            admin,
            "Spring launch",
            templateId,
            token,
            segmentId,
            CustomHoldoutShareBps);
        var copyResponse = await CopyAsync(admin, sourceId, null, token);
        copyResponse.StatusCode.Should().Be(HttpStatusCode.Created);
        var copy = await AuthTestClient.ReadJsonAsync(copyResponse, token);
        var copyId = copy.GetProperty(IdProperty).GetGuid();
        copyResponse.Headers.Location.Should().NotBeNull();
        copyResponse.Headers.Location!.ToString().Should().EndWith($"{CampaignsRoutes.Campaigns}/{copyId:D}");
        copyId.Should().NotBe(sourceId);
        copy.GetProperty(NameProperty).GetString().Should().Be("Spring launch" + CopyNameSuffix);
        copy.GetProperty(StatusProperty).GetString().Should().Be(CampaignStatuses.Draft);
        copy.GetProperty(SourceProperty).GetString().Should().Be(CampaignSources.User);
        copy.GetProperty(TemplateIdProperty).GetGuid().Should().Be(templateId);
        copy.GetProperty(SegmentIdProperty).GetGuid().Should().Be(segmentId);
        copy.GetProperty(HoldoutShareProperty).GetInt32().Should().Be(CustomHoldoutShareBps);
        copy.GetProperty(HoldoutSeedProperty).GetString().Should().Be(copyId.ToString("D"));
        foreach (var instant in new[] { AudienceFrozenAtProperty, ScheduledAtProperty, PausedAtProperty, StartedAtProperty, CompletedAtProperty })
        {
            copy.GetProperty(instant).ValueKind.Should().Be(JsonValueKind.Null, $"{instant} starts empty on a copy");
        }

        // A caller-supplied name wins and is trimmed; an over-long name fails validation.
        var customCopy = await CopyAsync(admin, sourceId, "  Autumn launch  ", token);
        customCopy.StatusCode.Should().Be(HttpStatusCode.Created);
        (await AuthTestClient.ReadJsonAsync(customCopy, token)).GetProperty(NameProperty).GetString().Should().Be("Autumn launch");
        var tooLongCopy = await CopyAsync(admin, sourceId, new string('x', CampaignsLimits.NameMaximumLength + 1), token);
        tooLongCopy.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await AuthTestClient.ReadJsonAsync(tooLongCopy, token)).GetProperty(ProblemCodeProperty).GetString()
            .Should().Be(ErrorCodes.ValidationFailed);

        // A ready campaign copies as a fresh draft with its audience unfrozen.
        var readyId = await CreateCampaignAsync(admin, "Ready source", templateId, token);
        await CampaignSendHarness.PrepareAsync(_factory, admin, owner.OrganizationId, readyId, token);
        var readyCopy = await CopyAsync(admin, readyId, null, token);
        readyCopy.StatusCode.Should().Be(HttpStatusCode.Created);
        var readyCopyView = await AuthTestClient.ReadJsonAsync(readyCopy, token);
        readyCopyView.GetProperty(StatusProperty).GetString().Should().Be(CampaignStatuses.Draft);
        readyCopyView.GetProperty(AudienceFrozenAtProperty).ValueKind.Should().Be(JsonValueKind.Null);

        // A completed demo-seed campaign copies as a fresh user draft with all lifecycle instants cleared.
        var completedId = await CreateCampaignAsync(admin, "Completed source", templateId, token);
        await CampaignSendHarness.PrepareAsync(_factory, admin, owner.OrganizationId, completedId, token, MinimumHoldout, MinimumTreatment);
        (await CampaignSendHarness.StartAsync(admin, completedId, "copy-complete-start", token)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        await CampaignSendHarness.RunSendJobAsync(_factory, owner.OrganizationId, completedId, token);
        (await ReadCampaignStatusAsync(completedId, token)).Should().Be(CampaignStatuses.Completed);
        await ExecuteSqlAsync(MarkDemoSeedSql, completedId, token);
        var completedCopy = await CopyAsync(admin, completedId, null, token);
        completedCopy.StatusCode.Should().Be(HttpStatusCode.Created);
        var completedCopyView = await AuthTestClient.ReadJsonAsync(completedCopy, token);
        completedCopyView.GetProperty(StatusProperty).GetString().Should().Be(CampaignStatuses.Draft);
        completedCopyView.GetProperty(SourceProperty).GetString().Should().Be(CampaignSources.User);
        completedCopyView.GetProperty(NameProperty).GetString().Should().Be("Completed source" + CopyNameSuffix);
        foreach (var instant in new[] { AudienceFrozenAtProperty, ScheduledAtProperty, PausedAtProperty, StartedAtProperty, CompletedAtProperty })
        {
            completedCopyView.GetProperty(instant).ValueKind.Should().Be(JsonValueKind.Null);
        }

        // Archived template or segment references make the copy not found.
        var archivedTemplateId = await CampaignSendHarness.CreateTemplateAsync(admin, token);
        var archivedTemplateCampaign = await CreateCampaignAsync(admin, "Archived template", archivedTemplateId, token);
        (await admin.DeleteAsync(IdentityApi.Route(CampaignsRoutes.TemplateById, archivedTemplateId), token))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        var copyMissingTemplate = await CopyAsync(admin, archivedTemplateCampaign, null, token);
        copyMissingTemplate.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuthTestClient.ReadJsonAsync(copyMissingTemplate, token)).GetProperty(ProblemCodeProperty).GetString()
            .Should().Be(CampaignsErrorCodes.TemplateNotFound);

        var archivedSegmentId = await CreateSegmentAsync(admin, "Archived audience", token);
        var archivedSegmentCampaign = await CreateCampaignAsync(admin, "Archived segment", templateId, token, archivedSegmentId);
        (await admin.DeleteAsync(IdentityApi.Route(CampaignsRoutes.SegmentById, archivedSegmentId), token))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        var copyMissingSegment = await CopyAsync(admin, archivedSegmentCampaign, null, token);
        copyMissingSegment.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuthTestClient.ReadJsonAsync(copyMissingSegment, token)).GetProperty(ProblemCodeProperty).GetString()
            .Should().Be(CampaignsErrorCodes.SegmentNotFound);

        // Copying a score-targeted campaign needs the insights ML permission.
        var rankedId = await CreateCampaignAsync(
            admin,
            "Ranked source",
            templateId,
            token,
            targetingMode: CampaignTargetingModes.TopUplift,
            targetingShareBps: 5000);
        var roleId = await AccessTestData.AddCustomRoleAsync(
            _factory.Services,
            owner.OrganizationId,
            CampaignManagerRoleCode,
            Permissions.CampaignsManage,
            token);
        var (_, managerEmail) = await IdentitySetup.AddMemberAsync(_factory, owner.OrganizationId, roleId, token);
        var managerTokens = await IdentityApi.SignInAsync(_factory, managerEmail, token);
        using var manager = CrmApi.Client(_factory, managerTokens.AccessToken);
        var rankedCopy = await CopyAsync(manager, rankedId, null, token);
        rankedCopy.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await AuthTestClient.ReadJsonAsync(rankedCopy, token)).GetProperty(ProblemCodeProperty).GetString()
            .Should().Be(CampaignsErrorCodes.CampaignTargetingNotPermitted);

        // Tenant isolation: a stranger copies nothing.
        var stranger = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var strangerClient = CrmApi.Client(_factory, stranger.AccessToken);
        var strangerCopy = await CopyAsync(strangerClient, sourceId, null, token);
        strangerCopy.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AuthTestClient.ReadJsonAsync(strangerCopy, token)).GetProperty(ProblemCodeProperty).GetString()
            .Should().Be(CampaignsErrorCodes.CampaignNotFound);
    }

    private async Task<Guid> CreateCampaignAsync(
        HttpClient admin,
        string name,
        Guid templateId,
        CancellationToken cancellationToken,
        Guid? segmentId = null,
        int holdoutShareBps = HoldoutShareBps,
        string targetingMode = CampaignTargetingModes.All,
        int? targetingShareBps = null)
    {
        var response = await admin.PostAsJsonAsync(
            CampaignsRoutes.Campaigns,
            new { name, templateId, segmentId, holdoutShareBps, targetingMode, targetingShareBps },
            cancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await AuthTestClient.ReadJsonAsync(response, cancellationToken)).GetProperty(IdProperty).GetGuid();
    }

    private static async Task<Guid> CreateSegmentAsync(HttpClient admin, string name, CancellationToken cancellationToken)
    {
        var response = await admin.PostAsJsonAsync(CampaignsRoutes.Segments, new { name, definition = (object?)null }, cancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await AuthTestClient.ReadJsonAsync(response, cancellationToken)).GetProperty(IdProperty).GetGuid();
    }

    private static Task<HttpResponseMessage> CancelAsync(HttpClient client, Guid campaignId, CancellationToken cancellationToken) =>
        client.PostAsync(IdentityApi.Route(CampaignsRoutes.CampaignCancel, campaignId), null, cancellationToken);

    private static Task<HttpResponseMessage> PauseAsync(HttpClient client, Guid campaignId, CancellationToken cancellationToken) =>
        client.PostAsync(IdentityApi.Route(CampaignsRoutes.CampaignPause, campaignId), null, cancellationToken);

    private static Task<HttpResponseMessage> ScheduleAsync(
        HttpClient client,
        Guid campaignId,
        DateTimeOffset? scheduledAt,
        CancellationToken cancellationToken) =>
        client.PutAsJsonAsync(
            IdentityApi.Route(CampaignsRoutes.CampaignSchedule, campaignId),
            new { scheduledAt },
            cancellationToken);

    private static async Task<HttpResponseMessage> CopyAsync(
        HttpClient client,
        Guid campaignId,
        string? name,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, IdentityApi.Route(CampaignsRoutes.CampaignCopy, campaignId))
        {
            Content = JsonContent.Create(new { name }),
        };
        return await client.SendAsync(request, cancellationToken);
    }

    private async Task<string> ReadCampaignStatusAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT status FROM campaigns.campaigns WHERE id = @campaign", connection);
        command.Parameters.AddWithValue("campaign", campaignId);
        return (string)(await command.ExecuteScalarAsync(cancellationToken))!;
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

    private async Task ExecuteSqlAsync(string sql, Guid campaignId, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("campaign", campaignId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
