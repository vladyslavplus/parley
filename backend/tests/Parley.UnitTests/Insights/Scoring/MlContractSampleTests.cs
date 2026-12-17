using System.Text.Json;
using System.Text.Json.Nodes;
using AwesomeAssertions;
using Parley.Insights.Features.Scoring.Client;
using Xunit;

namespace Parley.UnitTests.Insights.Scoring;

/// <summary>
/// The committed ML contract samples round-trip through the backend DTOs: every wire name, nullability and shape the
/// scoring service produces is read and written with the same JSON.
/// </summary>
public sealed class MlContractSampleTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task ClvScoreResponse_RoundTripsTheValidSample()
    {
        var response = await ReadAsync<ClvScoreResponse>("clv_response_valid.json");

        response.ModelName.Should().Be("clv_bgnbd_gg");
        response.ModelVersion.Should().Be("clv_bgnbd_gg-20261110-8358355");
        response.FeatureSchemaVersion.Should().Be(1);
        response.Provenance.Should().Be("stub");
        response.Rejected.Should().BeEmpty();
        response.Scores.Should().HaveCount(2);
        var score = response.Scores[0];
        score.SubjectId.Should().Be("0192f5a1-0000-7000-8000-000000000001");
        score.Clv.Should().Be(944.9288199335m);
        score.ClvLow.Should().Be(939.6442855569m);
        score.ClvHigh.Should().Be(949.4905333659m);
        score.PAlive.Should().Be(0.9814765879m);
        score.ExpectedPurchases.Should().Be(4.483803555m);
        score.ExpectedAvgValue.Should().Be(210.7426894038m);
        score.HorizonDays.Should().Be(365);
        score.IsColdStart.Should().BeFalse();

        await AssertRoundTripAsync("clv_response_valid.json", response);
    }

    [Fact]
    public async Task ModelsResponse_RoundTripsTheValidSample_IncludingTheOrganizationModel()
    {
        var response = await ReadAsync<ScoringModelsResponse>("models_response.json");

        response.Models.Should().HaveCount(3);
        response.Models.Where(model => model.OrganizationId is null).Should().HaveCount(2);
        var org = response.Models.Single(model => model.OrganizationId is not null);
        org.OrganizationId.Should().Be(Guid.Parse("0192f5a1-0000-7000-8000-0000000000aa"));
        org.Provenance.Should().Be("org_orders");
        org.IsDefault.Should().BeFalse();
        org.Version.Should().Be("clv_bgnbd_gg-org-0192f5a1-20261216-d9ccb1c");
        org.Metrics.GetProperty("customers").GetInt32().Should().Be(60);

        await AssertRoundTripAsync("models_response.json", response);
    }

    [Fact]
    public async Task ClvFitRequest_RoundTripsTheValidSample()
    {
        var request = await ReadAsync<ClvFitRequest>("clv_fit_request_valid.json");

        request.OrganizationId.Should().Be(Guid.Parse("0192f5a1-0000-7000-8000-0000000000aa"));
        request.HorizonDays.Should().Be(365);
        request.BootstrapReplicates.Should().Be(10);
        request.Items.Should().HaveCount(60);
        var first = request.Items[0];
        first.Frequency.Should().Be(0);
        first.RecencyDaysSinceFirst.Should().Be(0);
        first.TenureDays.Should().Be(180);
        first.MonetaryValue.Should().Be(0m);

        await AssertRoundTripAsync("clv_fit_request_valid.json", request);
    }

    [Fact]
    public async Task ClvFitResponse_RoundTripsTheValidSample()
    {
        var response = await ReadAsync<ClvFitResponse>("clv_fit_response_valid.json");

        response.Model.ModelName.Should().Be("clv_bgnbd_gg");
        response.Model.Version.Should().Be("clv_bgnbd_gg-org-0192f5a1-20261216-d9ccb1c");
        response.Model.Kind.Should().Be("clv");
        response.Model.Provenance.Should().Be("org_orders");
        response.Model.OrganizationId.Should().Be(Guid.Parse("0192f5a1-0000-7000-8000-0000000000aa"));
        response.Model.IsDefault.Should().BeFalse();
        response.Model.Status.Should().Be("available");
        response.Model.TrainedAt.Should().Be("2026-12-16");
        response.Diagnostics.Customers.Should().Be(60);
        response.Diagnostics.RepeatCustomers.Should().Be(48);
        response.Diagnostics.GgCustomers.Should().Be(48);
        response.Diagnostics.FrequencyMonetaryPearson.Should().Be(0.0296m);
        response.Diagnostics.FrequencyMonetarySpearman.Should().Be(0.0235m);
        response.Diagnostics.PopulationMeanSpend.Should().Be(67.5475m);
        response.Diagnostics.PurchaseRatePerDay.Should().Be(0.0113m);
        response.Diagnostics.PopulationPriorClv.Should().Be(130.9312m);
        response.Diagnostics.BootstrapReplicatesSucceeded.Should().Be(10);

        await AssertRoundTripAsync("clv_fit_response_valid.json", response);
    }

    private static async Task<T> ReadAsync<T>(string fileName)
    {
        var json = await File.ReadAllTextAsync(SamplePath(fileName));
        var value = JsonSerializer.Deserialize<T>(json, JsonOptions);
        value.Should().NotBeNull();
        return value!;
    }

    private static async Task AssertRoundTripAsync<T>(string fileName, T value)
    {
        var expected = JsonNode.Parse(await File.ReadAllTextAsync(SamplePath(fileName)));
        var actual = JsonNode.Parse(JsonSerializer.Serialize(value, JsonOptions));
        JsonNode.DeepEquals(expected, actual).Should().BeTrue(
            $"{fileName} must round-trip through {typeof(T).Name} without changing the wire shape; actual: {actual?.ToJsonString()}");
    }

    private static string SamplePath(string fileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "ml", "contracts", "samples", fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException($"ml/contracts/samples/{fileName} was not found above the test binary.");
    }
}
