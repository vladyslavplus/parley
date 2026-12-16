using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Parley.Insights.Contracts.Rfm;
using Parley.Insights.Contracts.Scores;
using Parley.Insights.Domain.Daily;
using Parley.Insights.Domain.Ml;
using Parley.Insights.Domain.Rfm;
using Parley.Insights.Persistence;
using Parley.IntegrationTests.Infrastructure.Hosting;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.IntegrationTests.Insights.Scoring.Support;

/// <summary>
/// Seeds completed scoring runs, models, settings and RFM snapshots directly through the insights context, for tests whose
/// focus is the read paths rather than the scoring run itself.
/// </summary>
public static class InsightsSeed
{
    public const string UpliftVersion = "crm_uplift-seed-v1";

    public const string ClvVersion = "clv_bgnbd_gg-seed-v1";

    public const int FeatureSchemaVersion = 1;

    public static async Task SeedCompletedRunsAsync(
        IdentityApiFactory factory,
        Guid organizationId,
        IReadOnlyDictionary<Guid, decimal> upliftScores,
        IReadOnlyDictionary<Guid, (decimal Clv, decimal PAlive)> clvScores,
        decimal contactCost = 0m,
        decimal? defaultConversionValue = null,
        IReadOnlyDictionary<Guid, string>? upliftSegments = null,
        IReadOnlyDictionary<Guid, string>? clvSegments = null,
        CancellationToken cancellationToken = default)
    {
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().Set(organizationId);
        var dbContext = scope.ServiceProvider.GetRequiredService<InsightsDbContext>();
        var now = factory.Clock.GetUtcNow().UtcDateTime;

        dbContext.ModelVersions.Add(new ModelVersion
        {
            ModelName = ScoringModelNames.Uplift,
            Version = UpliftVersion,
            Kind = ScoreKinds.Uplift,
            FeatureSchemaVersion = FeatureSchemaVersion,
            Provenance = ScoringProvenances.SemiSynthetic,
            TrainedAt = now.AddDays(-1),
            Metrics = "{}",
            IsServiceDefault = true,
            IsAvailable = true,
            SyncedAt = now,
        });
        dbContext.ModelVersions.Add(new ModelVersion
        {
            ModelName = ScoringModelNames.Clv,
            Version = ClvVersion,
            Kind = ScoreKinds.Clv,
            FeatureSchemaVersion = FeatureSchemaVersion,
            Provenance = ScoringProvenances.SemiSynthetic,
            TrainedAt = now.AddDays(-1),
            Metrics = "{}",
            IsServiceDefault = true,
            IsAvailable = true,
            SyncedAt = now,
        });

        var setting = await dbContext.MlSettings.IgnoreQueryFilters()
            .FirstOrDefaultAsync(row => row.OrganizationId == organizationId, cancellationToken);
        if (setting is null)
        {
            setting = new MlSetting { OrganizationId = organizationId };
            dbContext.MlSettings.Add(setting);
        }

        setting.MlEnabled = true;
        setting.ActiveUpliftVersion = UpliftVersion;
        setting.ActiveClvVersion = ClvVersion;
        setting.ContactCost = contactCost;
        setting.DefaultConversionValue = defaultConversionValue;

        if (upliftScores.Count > 0)
        {
            var run = AddRun(dbContext, organizationId, ScoreKinds.Uplift, ScoringModelNames.Uplift, UpliftVersion, upliftScores.Count, now);
            foreach (var (contactId, value) in upliftScores)
            {
                var segment = upliftSegments is not null && upliftSegments.TryGetValue(contactId, out var configured)
                    ? configured
                    : UpliftSegmentNames.Persuadable;
                var score = NewScore(
                    organizationId,
                    run.Id,
                    contactId,
                    ScoreKinds.Uplift,
                    ScoringModelNames.Uplift,
                    UpliftVersion,
                    value,
                    new Dictionary<string, object?>
                    {
                        ["segment"] = segment,
                        ["p_treated"] = 0.3m,
                        ["p_control"] = 0.1m,
                    },
                    now);
                dbContext.Scores.Add(score);
                dbContext.LatestScores.Add(NewLatestScore(score));
            }
        }

        if (clvScores.Count > 0)
        {
            var run = AddRun(dbContext, organizationId, ScoreKinds.Clv, ScoringModelNames.Clv, ClvVersion, clvScores.Count, now);
            foreach (var (contactId, values) in clvScores)
            {
                var payload = new Dictionary<string, object?>
                {
                    ["p_alive"] = values.PAlive,
                    ["expected_purchases"] = 2m,
                    ["expected_avg_value"] = values.Clv / 2m,
                    ["horizon_days"] = 365,
                };
                if (clvSegments is not null && clvSegments.TryGetValue(contactId, out var segment))
                {
                    payload["segment"] = segment;
                }

                var score = NewScore(
                    organizationId,
                    run.Id,
                    contactId,
                    ScoreKinds.Clv,
                    ScoringModelNames.Clv,
                    ClvVersion,
                    values.Clv,
                    payload,
                    now);
                dbContext.Scores.Add(score);
                dbContext.LatestScores.Add(NewLatestScore(score));
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public static async Task SeedRfmDayAsync(
        IdentityApiFactory factory,
        Guid organizationId,
        DateOnly asOf,
        IReadOnlyDictionary<Guid, Guid?> ownerByContact,
        CancellationToken cancellationToken = default)
    {
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>().Set(organizationId);
        var dbContext = scope.ServiceProvider.GetRequiredService<InsightsDbContext>();
        var now = factory.Clock.GetUtcNow().UtcDateTime;
        foreach (var (contactId, ownerUserId) in ownerByContact)
        {
            dbContext.RfmSnapshots.Add(new RfmSnapshot
            {
                OrganizationId = organizationId,
                ContactId = contactId,
                OwnerUserId = ownerUserId,
                AsOf = asOf,
                RecencyDays = 5,
                Frequency = 1,
                Monetary = 100m,
                RTier = 3,
                FTier = 3,
                MTier = 3,
                Segment = RfmSegmentNames.Regular,
            });
        }

        var run = await dbContext.DailyRuns.IgnoreQueryFilters()
            .FirstOrDefaultAsync(row => row.OrganizationId == organizationId && row.AsOf == asOf, cancellationToken);
        if (run is null)
        {
            dbContext.DailyRuns.Add(new DailyRun
            {
                OrganizationId = organizationId,
                AsOf = asOf,
                RfmCompletedAt = now,
            });
        }
        else
        {
            run.RfmCompletedAt = now;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static ScoringRun AddRun(
        InsightsDbContext dbContext,
        Guid organizationId,
        string kind,
        string modelName,
        string modelVersion,
        int scored,
        DateTime now)
    {
        var run = new ScoringRun
        {
            OrganizationId = organizationId,
            Kind = kind,
            ModelName = modelName,
            ModelVersion = modelVersion,
            FeatureSchemaVersion = FeatureSchemaVersion,
            Status = ScoringRunStatuses.Completed,
            ContactsTotal = scored,
            ContactsScored = scored,
            StartedAt = now.AddMinutes(-1),
            FinishedAt = now,
        };
        dbContext.ScoringRuns.Add(run);
        return run;
    }

    private static LatestScore NewLatestScore(Score score) => new()
    {
        OrganizationId = score.OrganizationId,
        ContactId = score.ContactId,
        ScoreKind = score.ScoreKind,
        ScoreId = score.Id,
        Value = score.Value,
        Payload = score.Payload,
        ModelName = score.ModelName,
        ModelVersion = score.ModelVersion,
        ScoredAt = score.ScoredAt,
    };

    private static Score NewScore(
        Guid organizationId,
        Guid runId,
        Guid contactId,
        string kind,
        string modelName,
        string modelVersion,
        decimal value,
        Dictionary<string, object?> payload,
        DateTime now) => new()
        {
            OrganizationId = organizationId,
            ScoringRunId = runId,
            ContactId = contactId,
            ScoreKind = kind,
            ModelName = modelName,
            ModelVersion = modelVersion,
            FeatureSchemaVersion = FeatureSchemaVersion,
            Value = value,
            Payload = JsonSerializer.Serialize(payload),
            ScoredAt = now,
        };
}
