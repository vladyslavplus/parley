using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Parley.Api.Controllers.Campaigns;
using Parley.Api.Controllers.Insights;
using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Domain.Campaigns;
using Parley.Insights.Contracts.Clv;
using Parley.Insights.Contracts.Scores;
using Parley.Insights.Domain.Ml;
using Parley.Insights.Persistence;
using Parley.IntegrationTests.Campaigns.Send.Support;
using Parley.IntegrationTests.Crm.Support;
using Parley.IntegrationTests.Identity.Support;
using Parley.IntegrationTests.Infrastructure.Auth;
using Parley.IntegrationTests.Infrastructure.Fixtures;
using Parley.IntegrationTests.Infrastructure.Hosting;
using Parley.IntegrationTests.Insights.Scoring.Support;
using Parley.SharedKernel.Tenancy.Abstractions;
using Xunit;

namespace Parley.IntegrationTests.Campaigns.Prepare;

/// <summary>
/// Value-based campaign targeting and CLV segment filtering: expected value ranks minus contact cost, non-profitable
/// recipients are refused, and a CLV segment narrows the preview and frozen audience to its members.
/// </summary>
public sealed class ExpectedValueTargetingTests(PostgresFixture postgres, MailpitFixture mailpit) : IAsyncLifetime
{
    private const int HoldoutShareBps = 5000;

    private const int TargetingShareBps = 5000;

    private const decimal Uplift = 0.2m;

    private const decimal ContactCost = 5m;

    private const decimal DefaultConversionValue = 100m;

    private const string ClvVersionV2 = "clv_bgnbd_gg-seed-v2";

    private const string IdProperty = "id";

    private const string CountProperty = "count";

    private const string ModelVersionProperty = "targetingModelVersion";

    private const string ModelNameProperty = "targetingModelName";

    private const string ErrorCodeProperty = "code";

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
    public async Task TopExpectedValue_RanksByValueMinusCost_ExcludesDoNotDisturbAndNonPositive_AndRefusesNoProfitableRecipients()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var templateId = await CampaignSendHarness.CreateTemplateAsync(admin, token);
        var contacts = new List<Guid>();
        for (var index = 0; index < 8; index++)
        {
            contacts.Add(CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, CampaignSendHarness.ContactAt($"eval{index}"), token)));
        }

        var clvValues = new[]
        {
            (Clv: 300m, PAlive: 0.9m),
            (Clv: 200m, PAlive: 0.9m),
            (Clv: 150m, PAlive: 0.9m),
            (Clv: 120m, PAlive: 0.9m),
            (Clv: 100m, PAlive: 0.9m),
            (Clv: 80m, PAlive: 0.9m),
            (Clv: 1000m, PAlive: 0.9m),
            (Clv: 10m, PAlive: 0.9m),
        };
        var upliftScores = contacts.ToDictionary(contactId => contactId, _ => Uplift);
        var clvScores = contacts.Select((contactId, index) => (contactId, values: clvValues[index]))
            .ToDictionary(entry => entry.contactId, entry => entry.values);
        var upliftSegments = contacts.ToDictionary(contactId => contactId, _ => UpliftSegmentNames.Persuadable);
        upliftSegments[contacts[6]] = UpliftSegmentNames.DoNotDisturb;
        await InsightsSeed.SeedCompletedRunsAsync(
            _factory,
            owner.OrganizationId,
            upliftScores,
            clvScores,
            contactCost: ContactCost,
            upliftSegments: upliftSegments,
            cancellationToken: token);

        var campaignId = await CampaignSendHarness.CreateCampaignAsync(
            admin,
            templateId,
            HoldoutShareBps,
            CampaignTargetingModes.TopExpectedValue,
            TargetingShareBps,
            token);
        await CampaignSendHarness.PrepareAsync(_factory, admin, owner.OrganizationId, campaignId, token, minimumHoldout: 1, minimumTreatment: 1);

        var expectedValues = new[]
        {
            55m, 35m, 25m, 19m, 15m, 11m, 195m, -3m,
        };
        var rows = await ReadRecipientRowsAsync(campaignId, token);
        rows.Should().HaveCount(8);
        rows.Should().OnlyContain(row => row.ScoreKind == ScoreKinds.ExpectedValue);
        rows.Should().OnlyContain(row => row.ModelVersion == InsightsSeed.UpliftVersion);
        foreach (var (contactId, index) in contacts.Select((contactId, index) => (contactId, index)))
        {
            rows.Single(row => row.ContactId == contactId).ScoreValue.Should().Be(
                expectedValues[index],
                "the score is uplift times the positive CLV minus contact cost");
        }

        rows.Select(row => row.Rank).Should().BeEquivalentTo(Enumerable.Range(1, 8).Select(rank => (int?)rank));
        var targeted = rows.Where(row => row.IsTargeted).ToList();
        targeted.Select(row => row.ContactId).Should().BeEquivalentTo(contacts.Take(3),
            "the top 50% of the seven non-do-not-disturb candidates targets the three best expected values");
        rows.Single(row => row.ContactId == contacts[6]).IsTargeted.Should().BeFalse("a do-not-disturb contact is never targeted");
        rows.Single(row => row.ContactId == contacts[7]).IsTargeted.Should().BeFalse("a non-positive expected value is never targeted");
        rows.Should().HaveCount(rows.Select(row => row.Arm).Distinct().Count() * 4, "all rows exist symmetrically across both arms");

        var detail = await AuthTestClient.ReadJsonAsync(
            await admin.GetAsync(IdentityApi.Route(CampaignsRoutes.CampaignById, campaignId), token),
            token);
        detail.GetProperty(ModelVersionProperty).GetString().Should().Be(InsightsSeed.UpliftVersion);
        detail.GetProperty(ModelNameProperty).GetString().Should().Be(ScoringModelNames.Uplift);

        var settings = await AuthTestClient.ReadJsonAsync(await admin.GetAsync(InsightsRoutes.MlSettings, token), token);
        var version = settings.GetProperty("version").GetUInt32();
        (await admin.PutAsJsonAsync(
            InsightsRoutes.MlSettings,
            new { mlEnabled = true, version, contactCost = 1000m },
            token)).EnsureSuccessStatusCode();

        var unprofitableCampaign = await CampaignSendHarness.CreateCampaignAsync(
            admin,
            templateId,
            HoldoutShareBps,
            CampaignTargetingModes.TopExpectedValue,
            TargetingShareBps,
            token);
        var refused = await admin.PostAsync(
            IdentityApi.Route(CampaignsRoutes.CampaignPrepare, unprofitableCampaign),
            null,
            token);
        refused.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await AuthTestClient.ReadJsonAsync(refused, token)).GetProperty(ErrorCodeProperty).GetString()
            .Should().Be(CampaignsErrorCodes.CampaignNoProfitableRecipients);
    }

    [Fact]
    public async Task ClvSegment_FiltersPreviewAndFrozenAudience_AndIsRefusedWithoutClvScores()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var templateId = await CampaignSendHarness.CreateTemplateAsync(admin, token);
        var contacts = new List<Guid>();
        for (var index = 0; index < 4; index++)
        {
            contacts.Add(CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, CampaignSendHarness.ContactAt($"clvseg{index}"), token)));
        }

        var previewBody = new { clvSegments = new[] { ClvSegmentNames.HighValueActive } };
        var missing = await admin.PostAsJsonAsync(CampaignsRoutes.SegmentPreview, previewBody, token);
        missing.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CrmApi.ErrorCodeAsync(missing, token)).Should().Be(CampaignsErrorCodes.SegmentClvNotAvailable);

        var segmentCreated = await admin.PostAsJsonAsync(
            CampaignsRoutes.Segments,
            new { name = "Active CLV", definition = new { clvSegments = new[] { ClvSegmentNames.HighValueActive, ClvSegmentNames.LowValueActive } } },
            token);
        segmentCreated.StatusCode.Should().Be(HttpStatusCode.Created);
        var segmentId = (await AuthTestClient.ReadJsonAsync(segmentCreated, token)).GetProperty(IdProperty).GetGuid();

        var campaignCreated = await admin.PostAsJsonAsync(
            CampaignsRoutes.Campaigns,
            new
            {
                name = "CLV segment campaign",
                templateId,
                segmentId,
                holdoutShareBps = HoldoutShareBps,
                targetingMode = CampaignTargetingModes.All,
            },
            token);
        campaignCreated.StatusCode.Should().Be(HttpStatusCode.Created);
        var campaignId = (await AuthTestClient.ReadJsonAsync(campaignCreated, token)).GetProperty(IdProperty).GetGuid();
        var refused = await admin.PostAsync(IdentityApi.Route(CampaignsRoutes.CampaignPrepare, campaignId), null, token);
        refused.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CrmApi.ErrorCodeAsync(refused, token)).Should().Be(CampaignsErrorCodes.SegmentClvNotAvailable);

        var clvValues = new (decimal Clv, decimal PAlive)[]
        {
            (300m, 0.9m),
            (100m, 0.2m),
            (60m, 0.8m),
            (40m, 0.1m),
        };
        await InsightsSeed.SeedCompletedRunsAsync(
            _factory,
            owner.OrganizationId,
            new Dictionary<Guid, decimal>(),
            contacts.Select((contactId, index) => (contactId, clvValues[index]))
                .ToDictionary(entry => entry.contactId, entry => entry.Item2),
            cancellationToken: token);

        var activePreview = await admin.PostAsJsonAsync(
            CampaignsRoutes.SegmentPreview,
            new { clvSegments = new[] { ClvSegmentNames.HighValueActive, ClvSegmentNames.LowValueActive } },
            token);
        activePreview.StatusCode.Should().Be(HttpStatusCode.OK);
        var preview = await AuthTestClient.ReadJsonAsync(activePreview, token);
        preview.GetProperty(CountProperty).GetInt32().Should().Be(2);
        preview.GetProperty("sample").EnumerateArray().Select(id => id.GetGuid())
            .Should().BeEquivalentTo(new[] { contacts[0], contacts[2] });

        var atRiskPreview = await admin.PostAsJsonAsync(
            CampaignsRoutes.SegmentPreview,
            new { clvSegments = new[] { ClvSegmentNames.HighValueAtRisk } },
            token);
        atRiskPreview.StatusCode.Should().Be(HttpStatusCode.OK);
        (await AuthTestClient.ReadJsonAsync(atRiskPreview, token)).GetProperty(CountProperty).GetInt32().Should().Be(1);

        await CampaignSendHarness.PrepareAsync(_factory, admin, owner.OrganizationId, campaignId, token);
        var recipients = await ReadRecipientContactIdsAsync(campaignId, token);
        recipients.Should().BeEquivalentTo(new[] { contacts[0], contacts[2] });
    }

    [Fact]
    public async Task TopExpectedValue_WithActiveClvModelAndNoRun_UsesDefaultConversionValueNotPreviousClvScores()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var templateId = await CampaignSendHarness.CreateTemplateAsync(admin, token);
        var contacts = new List<Guid>();
        for (var index = 0; index < 3; index++)
        {
            contacts.Add(CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, CampaignSendHarness.ContactAt($"clvmodel{index}"), token)));
        }

        var upliftScores = contacts.ToDictionary(contactId => contactId, _ => Uplift);
        var previousClv = new (decimal Clv, decimal PAlive)[]
        {
            (300m, 0.9m),
            (200m, 0.9m),
            (150m, 0.9m),
        };
        var clvScores = contacts.Select((contactId, index) => (contactId, values: previousClv[index]))
            .ToDictionary(entry => entry.contactId, entry => entry.values);
        await InsightsSeed.SeedCompletedRunsAsync(
            _factory,
            owner.OrganizationId,
            upliftScores,
            clvScores,
            contactCost: ContactCost,
            defaultConversionValue: DefaultConversionValue,
            cancellationToken: token);
        await ActivateClvVersionWithoutRunAsync(owner.OrganizationId, ClvVersionV2, token);

        var campaignId = await CampaignSendHarness.CreateCampaignAsync(
            admin,
            templateId,
            HoldoutShareBps,
            CampaignTargetingModes.TopExpectedValue,
            TargetingShareBps,
            token);
        await CampaignSendHarness.PrepareAsync(_factory, admin, owner.OrganizationId, campaignId, token, minimumHoldout: 1, minimumTreatment: 1);

        var expected = (Uplift * DefaultConversionValue) - ContactCost;
        var rows = await ReadRecipientRowsAsync(campaignId, token);
        rows.Should().HaveCount(contacts.Count);
        rows.Should().OnlyContain(row => row.ScoreKind == ScoreKinds.ExpectedValue);
        rows.Should().OnlyContain(row => row.ScoreValue == expected, "the deactivated v1 CLV scores are not current for the active v2 model");
    }

    private async Task ActivateClvVersionWithoutRunAsync(Guid organizationId, string version, CancellationToken cancellationToken)
    {
        using var scope = _factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().Set(organizationId);
        var dbContext = scope.ServiceProvider.GetRequiredService<InsightsDbContext>();
        var now = _factory.Clock.GetUtcNow().UtcDateTime;
        dbContext.ModelVersions.Add(new ModelVersion
        {
            ModelName = ScoringModelNames.Clv,
            Version = version,
            Kind = ScoreKinds.Clv,
            FeatureSchemaVersion = InsightsSeed.FeatureSchemaVersion,
            Provenance = ScoringProvenances.SemiSynthetic,
            TrainedAt = now.AddDays(-1),
            Metrics = "{}",
            IsServiceDefault = false,
            IsAvailable = true,
            SyncedAt = now,
        });
        var setting = await dbContext.MlSettings.FirstAsync(cancellationToken);
        setting.ActiveClvVersion = version;
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task<List<RecipientRow>> ReadRecipientRowsAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT contact_id, arm, is_targeted, rank_in_audience, score_kind, score_value, model_version
            FROM campaigns.recipients WHERE campaign_id = @campaign
            """,
            connection);
        command.Parameters.AddWithValue("campaign", campaignId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<RecipientRow>();
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new RecipientRow(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetBoolean(2),
                reader.IsDBNull(3) ? null : reader.GetInt32(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetDecimal(5),
                reader.IsDBNull(6) ? null : reader.GetString(6)));
        }

        return rows;
    }

    private async Task<List<Guid>> ReadRecipientContactIdsAsync(Guid campaignId, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT contact_id FROM campaigns.recipients WHERE campaign_id = @campaign",
            connection);
        command.Parameters.AddWithValue("campaign", campaignId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var ids = new List<Guid>();
        while (await reader.ReadAsync(cancellationToken))
        {
            ids.Add(reader.GetGuid(0));
        }

        return ids;
    }

    private sealed record RecipientRow(
        Guid ContactId,
        string Arm,
        bool IsTargeted,
        int? Rank,
        string? ScoreKind,
        decimal? ScoreValue,
        string? ModelVersion);
}
