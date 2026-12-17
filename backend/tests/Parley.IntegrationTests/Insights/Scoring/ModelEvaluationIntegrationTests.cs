using System.Net;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Parley.Api.Controllers.Insights;
using Parley.Identity.Authorization.Seed;
using Parley.Insights.Contracts.Errors;
using Parley.Insights.Features.Scoring.Client;
using Parley.Insights.Features.Scoring.Models;
using Parley.IntegrationTests.Crm.Support;
using Parley.IntegrationTests.Identity.Support;
using Parley.IntegrationTests.Infrastructure.Auth;
using Parley.IntegrationTests.Infrastructure.Fixtures;
using Parley.IntegrationTests.Infrastructure.Hosting;
using Parley.IntegrationTests.Insights.Scoring.Support;
using Xunit;

namespace Parley.IntegrationTests.Insights.Scoring;

/// <summary>
/// The model evaluation read on the API host, with the scoring service replaced by <see cref="FakeScoringService"/>: the body
/// comes back as a camelCase view, a found answer is cached per version, and a version the service cannot give an evaluation
/// for is a localized 404 with a stable code.
/// </summary>
public sealed class ModelEvaluationIntegrationTests(PostgresFixture postgres, MailpitFixture mailpit) : IAsyncLifetime
{
    private const string ApiKey = "test-key";

    private const string ApiKeyConfigurationKey = "Insights:Scoring:ApiKey";

    private const string VersionPlaceholder = "{version}";

    private readonly FakeScoringService _scoring = new();

    private IdentityApiFactory _factory = null!;

    public async ValueTask InitializeAsync()
    {
        await postgres.ResetDataAsync(TestContext.Current.CancellationToken);
        _factory = new IdentityApiFactory(
            postgres,
            mailpit,
            extraConfiguration: new Dictionary<string, string?> { [ApiKeyConfigurationKey] = ApiKey },
            extraServices: services => services.AddHttpClient<ScoringServiceClient>()
                .ConfigurePrimaryHttpMessageHandler(() => _scoring));
    }

    public ValueTask DisposeAsync()
    {
        _factory.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Evaluation_IsReturnedAsAView_CachedPerVersion_AndMissingOnesAreNotFound()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        var admin = CrmApi.Client(_factory, owner.AccessToken);
        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ScoringModelsSyncJob>().ExecuteAsync(null, token);
        }

        var first = await admin.GetAsync(RouteOf(FakeScoringService.ModelVersion), token);
        var second = await admin.GetAsync(RouteOf(FakeScoringService.ModelVersion), token);

        first.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await AuthTestClient.ReadJsonAsync(first, token);
        body.GetProperty("modelVersion").GetString().Should().Be(FakeScoringService.ModelVersion);
        body.GetProperty("learner").GetString().Should().Be(FakeScoringService.Learner);
        body.GetProperty("metrics")[0].GetProperty("key").GetString().Should().Be("share_of_perfect_gain");
        body.GetProperty("curves").GetProperty("qini").GetProperty("points").GetArrayLength().Should().Be(21);
        body.GetProperty("deciles").GetArrayLength().Should().Be(10);
        body.GetProperty("deciles")[0].GetProperty("trueUplift").ValueKind.Should().Be(JsonValueKind.Null);
        second.StatusCode.Should().Be(HttpStatusCode.OK);
        _scoring.EvaluationRequests.Should().Be(1, "the second read of the same version is served from the cache");

        foreach (var version in new[] { FakeScoringService.VersionWithoutEvaluation, "crm_uplift-unknown" })
        {
            var missing = await admin.GetAsync(RouteOf(version), token);

            missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await AuthTestClient.ReadJsonAsync(missing, token)).GetProperty("code").GetString()
                .Should().Be(InsightsErrorCodes.ScoringEvaluationNotFound);
        }
    }

    [Fact]
    public async Task Evaluation_RequiresTheMlViewPermission()
    {
        var token = TestContext.Current.CancellationToken;
        var owner = await IdentitySetup.CreateOwnerAsync(_factory, mailpit, token);
        var viewer = await CrmApi.AddMemberAsync(_factory, owner.OrganizationId, SystemRoleSeed.ViewerRoleId, token);

        var response = await CrmApi.Client(_factory, viewer.AccessToken).GetAsync(RouteOf(FakeScoringService.ModelVersion), token);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        _scoring.EvaluationRequests.Should().Be(0);
    }

    private static string RouteOf(string version) => InsightsRoutes.ModelEvaluation.Replace(VersionPlaceholder, version, StringComparison.Ordinal);
}
