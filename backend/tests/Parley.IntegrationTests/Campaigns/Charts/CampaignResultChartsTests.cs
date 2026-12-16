using System.Net;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Parley.Api.Controllers.Campaigns;
using Parley.Campaigns.Contracts.Errors;
using Parley.Campaigns.Domain.Campaigns;
using Parley.Campaigns.Domain.Recipients;
using Parley.Campaigns.Features.Campaigns.Attribution;
using Parley.Campaigns.Persistence;
using Parley.Identity.Authorization.Seed;
using Parley.IntegrationTests.Campaigns.Send.Support;
using Parley.IntegrationTests.Crm.Support;
using Parley.IntegrationTests.Identity.Support;
using Parley.IntegrationTests.Infrastructure.Auth;
using Parley.IntegrationTests.Infrastructure.Fixtures;
using Parley.IntegrationTests.Infrastructure.Hosting;
using Parley.SharedKernel.Tenancy.Abstractions;
using Xunit;

namespace Parley.IntegrationTests.Campaigns.Charts;

/// <summary>
/// Campaign result charts: the cumulative daily series matches the stored result on its final day, the ten score deciles
/// order the highest-scored recipients first, tenant isolation hides another organization's campaign and an uncalculated
/// campaign answers with empty charts.
/// </summary>
public sealed class CampaignResultChartsTests(PostgresFixture postgres, MailpitFixture mailpit) : IAsyncLifetime
{
    private const int RecipientCount = 12;
    private const int AttributionWindowDays = 14;
    private const int HoldoutShareBps = 5000;
    private const string ScoreKind = "uplift";
    private const string Locale = "en";
    private const decimal OrderAmount = 20m;
    private const string HasResultsProperty = "hasResults";
    private const string WindowClosedProperty = "windowClosed";
    private const string ScoreKindProperty = "scoreKind";
    private const string SeriesProperty = "series";
    private const string DecilesProperty = "deciles";
    private const string DayProperty = "day";
    private const string TreatmentConversionsProperty = "treatmentConversions";
    private const string HoldoutConversionsProperty = "holdoutConversions";
    private const string LiftProperty = "lift";
    private const string LiftCiLowProperty = "liftCiLow";
    private const string LiftCiHighProperty = "liftCiHigh";
    private const string DecileProperty = "decile";
    private const string ScoreMaxProperty = "scoreMax";
    private const string ScoreMinProperty = "scoreMin";
    private const string ScoreMeanProperty = "scoreMean";
    private const string TreatmentProperty = "treatment";
    private const string HoldoutProperty = "holdout";
    private const string ConvertedProperty = "converted";
    private const string CodeProperty = "code";
    private const string TargetingAll = CampaignTargetingModes.All;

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
    public async Task CompletedCampaign_ReturnsSeriesMatchingResults_AndTenScoreDeciles_WithTenantIsolation()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var templateId = await CampaignSendHarness.CreateTemplateAsync(admin, token);
        var contactIds = new List<Guid>();
        for (var index = 0; index < RecipientCount; index++)
        {
            contactIds.Add(CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, CampaignSendHarness.ContactAt($"chart{index}"), token)));
        }

        var initialNow = _factory.Clock.GetUtcNow();
        var startedAt = initialNow.AddDays(-5).UtcDateTime;
        var campaignId = await SeedCompletedCampaignAsync(owner.OrganizationId, templateId, startedAt, contactIds, token);
        await RecordOrderAsync(admin, contactIds[0], startedAt.AddDays(1), token);
        await RecordOrderAsync(admin, contactIds[1], startedAt.AddDays(2), token);
        await RecordOrderAsync(admin, contactIds[2], startedAt.AddDays(3), token);
        var other = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var otherAdmin = CrmApi.Client(_factory, other.AccessToken);

        _factory.Clock.Advance(TimeSpan.FromDays(30));
        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<CampaignAttributionJob>()
                .ExecuteAsync(owner.OrganizationId, campaignId, token);
        }

        var results = await AuthTestClient.ReadJsonAsync(
            await admin.GetAsync(IdentityApi.Route(CampaignsRoutes.CampaignResults, campaignId), token),
            token);
        var chartsResponse = await admin.GetAsync(IdentityApi.Route(CampaignsRoutes.CampaignResultsCharts, campaignId), token);
        chartsResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var charts = await AuthTestClient.ReadJsonAsync(chartsResponse, token);

        charts.GetProperty(HasResultsProperty).GetBoolean().Should().BeTrue();
        charts.GetProperty(WindowClosedProperty).GetBoolean().Should().BeTrue();
        charts.GetProperty(ScoreKindProperty).GetString().Should().Be(ScoreKind);
        var series = charts.GetProperty(SeriesProperty).EnumerateArray().ToList();
        series.Should().HaveCount(AttributionWindowDays);
        series.Select(point => point.GetProperty(DayProperty).GetInt32()).Should().Equal(Enumerable.Range(1, AttributionWindowDays));
        var last = series[^1];
        last.GetProperty(TreatmentConversionsProperty).GetInt64().Should().Be(2);
        last.GetProperty(HoldoutConversionsProperty).GetInt64().Should().Be(1);
        last.GetProperty(LiftProperty).GetDouble().Should().BeApproximately(results.GetProperty(LiftProperty).GetDouble(), 1e-12);
        last.GetProperty(LiftCiLowProperty).GetDouble().Should().BeApproximately(results.GetProperty(LiftCiLowProperty).GetDouble(), 1e-12);
        last.GetProperty(LiftCiHighProperty).GetDouble().Should().BeApproximately(results.GetProperty(LiftCiHighProperty).GetDouble(), 1e-12);
        results.GetProperty(TreatmentProperty).GetProperty(ConvertedProperty).GetInt64().Should().Be(2);
        results.GetProperty(HoldoutProperty).GetProperty(ConvertedProperty).GetInt64().Should().Be(1);

        var deciles = charts.GetProperty(DecilesProperty).EnumerateArray().ToList();
        deciles.Should().HaveCount(10);
        deciles.Select(decile => decile.GetProperty(DecileProperty).GetInt32()).Should().Equal(Enumerable.Range(1, 10));
        deciles.Select(decile => decile.GetProperty(ScoreMaxProperty).GetDecimal()).Should().BeInDescendingOrder();
        deciles[0].GetProperty(ScoreMinProperty).GetDecimal().Should().Be(1.00m);
        deciles[0].GetProperty(ScoreMaxProperty).GetDecimal().Should().Be(1.00m);

        var hidden = await otherAdmin.GetAsync(IdentityApi.Route(CampaignsRoutes.CampaignResultsCharts, campaignId), token);
        hidden.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CrmApi.ErrorCodeAsync(hidden, token)).Should().Be(CampaignsErrorCodes.CampaignNotFound);
    }

    [Fact]
    public async Task DecileScores_AreHiddenFromViewer_AndShownToMarketer()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var templateId = await CampaignSendHarness.CreateTemplateAsync(admin, token);
        var contactIds = new List<Guid>();
        for (var index = 0; index < RecipientCount; index++)
        {
            contactIds.Add(CrmApi.IdOf(await CrmApi.CreateContactAsync(admin, CampaignSendHarness.ContactAt($"decile{index}"), token)));
        }

        var startedAt = _factory.Clock.GetUtcNow().AddDays(-5).UtcDateTime;
        var campaignId = await SeedCompletedCampaignAsync(owner.OrganizationId, templateId, startedAt, contactIds, token);
        var viewer = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.ViewerRoleId, token);
        using var viewerClient = CrmApi.Client(_factory, viewer.AccessToken);
        var marketer = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.MarketerRoleId, token);
        using var marketerClient = CrmApi.Client(_factory, marketer.AccessToken);
        _factory.Clock.Advance(TimeSpan.FromDays(30));
        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<CampaignAttributionJob>()
                .ExecuteAsync(owner.OrganizationId, campaignId, token);
        }

        var viewerResponse = await viewerClient.GetAsync(IdentityApi.Route(CampaignsRoutes.CampaignResultsCharts, campaignId), token);
        viewerResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var viewerCharts = await AuthTestClient.ReadJsonAsync(viewerResponse, token);
        var viewerDeciles = viewerCharts.GetProperty(DecilesProperty).EnumerateArray().ToList();
        viewerDeciles.Should().HaveCount(10);
        viewerDeciles.Should().OnlyContain(decile =>
            decile.GetProperty(ScoreMinProperty).ValueKind == JsonValueKind.Null
            && decile.GetProperty(ScoreMaxProperty).ValueKind == JsonValueKind.Null
            && decile.GetProperty(ScoreMeanProperty).ValueKind == JsonValueKind.Null);

        var marketerResponse = await marketerClient.GetAsync(IdentityApi.Route(CampaignsRoutes.CampaignResultsCharts, campaignId), token);
        marketerResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        var marketerCharts = await AuthTestClient.ReadJsonAsync(marketerResponse, token);
        var marketerDeciles = marketerCharts.GetProperty(DecilesProperty).EnumerateArray().ToList();
        marketerDeciles.Should().HaveCount(10);
        marketerDeciles[0].GetProperty(ScoreMinProperty).GetDecimal().Should().Be(1.00m);
        marketerDeciles[0].GetProperty(ScoreMaxProperty).GetDecimal().Should().Be(1.00m);
        marketerDeciles[0].GetProperty(ScoreMeanProperty).GetDouble().Should().BeApproximately(1.0, 1e-12);
    }

    [Fact]
    public async Task DraftCampaign_ReturnsNoResultsAndEmptyChartLists()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        using var admin = CrmApi.Client(_factory, owner.AccessToken);
        var templateId = await CampaignSendHarness.CreateTemplateAsync(admin, token);
        var campaignId = await CampaignSendHarness.CreateCampaignAsync(
            admin,
            templateId,
            HoldoutShareBps,
            TargetingAll,
            null,
            token);

        var response = await admin.GetAsync(IdentityApi.Route(CampaignsRoutes.CampaignResultsCharts, campaignId), token);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var charts = await AuthTestClient.ReadJsonAsync(response, token);
        charts.GetProperty(HasResultsProperty).GetBoolean().Should().BeFalse();
        charts.GetProperty(WindowClosedProperty).GetBoolean().Should().BeFalse();
        charts.GetProperty(ScoreKindProperty).ValueKind.Should().Be(JsonValueKind.Null);
        charts.GetProperty(SeriesProperty).GetArrayLength().Should().Be(0);
        charts.GetProperty(DecilesProperty).GetArrayLength().Should().Be(0);
    }

    private static async Task RecordOrderAsync(HttpClient admin, Guid contactId, DateTime orderedAt, CancellationToken cancellationToken)
    {
        var response = await OrderApi.RecordAsync(admin, contactId, new DateTimeOffset(DateTime.SpecifyKind(orderedAt, DateTimeKind.Utc)), OrderAmount, cancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    private async Task<Guid> SeedCompletedCampaignAsync(
        Guid organizationId,
        Guid templateId,
        DateTime startedAt,
        IReadOnlyList<Guid> contactIds,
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
                Name = $"Charts campaign {Guid.CreateVersion7():N}",
                TemplateId = templateId,
                Status = CampaignStatuses.Completed,
                HoldoutShareBps = HoldoutShareBps,
                HoldoutSeed = "charts-seed",
                TargetingMode = TargetingAll,
                ConversionRule = CampaignConversionRules.AnyOrder,
                AttributionWindowDays = AttributionWindowDays,
                StartedAt = startedAt,
                CompletedAt = startedAt.AddDays(1),
                Source = CampaignSources.User,
            };
            db.Campaigns.Add(campaign);
            for (var index = 0; index < contactIds.Count; index++)
            {
                db.Recipients.Add(new Recipient
                {
                    OrganizationId = organizationId,
                    CampaignId = campaign.Id,
                    ContactId = contactIds[index],
                    Arm = index % 2 == 0 ? HoldoutArms.Treatment : HoldoutArms.Holdout,
                    IsTargeted = true,
                    Locale = Locale,
                    ScoreKind = ScoreKind,
                    ScoreValue = 1.00m - (index * 0.05m),
                    RankInAudience = index + 1,
                });
            }

            await db.SaveChangesAsync(cancellationToken);
            return campaign.Id;
        }
        finally
        {
            tenant.Clear();
        }
    }
}
