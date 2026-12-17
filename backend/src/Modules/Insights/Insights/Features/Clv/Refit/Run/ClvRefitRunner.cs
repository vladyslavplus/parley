using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Parley.Crm.Contracts.Metrics;
using Parley.Insights.Contracts.Errors;
using Parley.Insights.Contracts.Scores;
using Parley.Insights.Domain.Ml;
using Parley.Insights.Features.Scoring.Client;
using Parley.Insights.Features.Scoring.Run;
using Parley.Insights.Options;
using Parley.Insights.Persistence;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Insights.Features.Clv.Refit.Run;

/// <summary>
/// One per-organization CLV refit: transitions the run to running, maps the organization's anonymized customer summaries to
/// the fit contract, calls the scoring service outside any transaction, verifies the returned model belongs to the
/// organization, and in one transaction registers it in the shared model registry and completes the run. Any failure ends
/// the run failed with a stable code; cancellation is recorded, then rethrown.
/// </summary>
public sealed class ClvRefitRunner(
    InsightsDbContext dbContext,
    ITenantContext tenantContext,
    ICrmCustomerMetricsReader metrics,
    ClvRefitServiceClient client,
    IOptions<InsightsScoringOptions> scoringOptions,
    IOptions<InsightsClvRefitOptions> refitOptions,
    TimeProvider timeProvider,
    ILogger<ClvRefitRunner> logger)
{
    /// <summary>Runs the refit. Never throws for a fit failure: the run ends failed with its code. Cancellation is recorded, then rethrown.</summary>
    public async Task RunAsync(Guid runId, CancellationToken cancellationToken)
    {
        var run = await dbContext.ClvRefitRuns.AsNoTracking()
            .Where(row => row.Id == runId)
            .Select(row => new { row.Status })
            .FirstOrDefaultAsync(cancellationToken);
        if (run is null || run.Status != ClvRefitRunStatuses.Queued)
        {
            // Already finished, or another worker owns it: a repeated job does nothing.
            return;
        }

        try
        {
            var startedAt = timeProvider.GetUtcNow().UtcDateTime;
            var started = await dbContext.ClvRefitRuns
                .Where(row => row.Id == runId && row.Status == ClvRefitRunStatuses.Queued)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(row => row.Status, ClvRefitRunStatuses.Running)
                        .SetProperty(row => row.StartedAt, startedAt),
                    cancellationToken);
            if (started != 1)
            {
                return;
            }

            await ExecuteAsync(runId, cancellationToken);
        }
        catch (ScoringServiceException exception)
        {
            logger.LogWarning("CLV refit run {ClvRefitRunId} failed with {ErrorCode}.", runId, exception.Code);
            await FailAsync(runId, exception.Code);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await FailAsync(runId, InsightsErrorCodes.ScoringCancelled);
            throw;
        }
        catch (Exception exception)
        {
            // The message of the exception is not logged with the run: it may carry request data.
            logger.LogError(
                "CLV refit run {ClvRefitRunId} failed unexpectedly with {ExceptionType}.",
                runId,
                exception.GetType().Name);
            await FailAsync(runId, InsightsErrorCodes.ClvRefitFailed);
            throw;
        }
    }

    private async Task ExecuteAsync(Guid runId, CancellationToken cancellationToken)
    {
        var mlEnabled = await dbContext.MlSettings.AsNoTracking()
            .AnyAsync(row => row.MlEnabled, cancellationToken);
        if (!mlEnabled)
        {
            throw new ScoringServiceException(InsightsErrorCodes.ClvRefitMlDisabled);
        }

        var organizationId = tenantContext.OrganizationId;
        var asOf = timeProvider.GetUtcNow();
        var batchSize = Math.Min(scoringOptions.Value.BatchSize, CrmCustomerMetricsContract.MaximumBatchSize);
        var maximumCustomers = refitOptions.Value.MaximumCustomers;
        var items = new List<ClvFitItemRequest>();
        Guid? after = null;
        while (true)
        {
            var batch = await metrics.ReadBatchAsync(after, batchSize, asOf, cancellationToken);
            if (batch.Count == 0)
            {
                break;
            }

            foreach (var row in batch)
            {
                if (!ScoringFeatureMapper.HasOrders(row))
                {
                    continue;
                }

                var features = ScoringFeatureMapper.Clv(row, asOf);
                items.Add(new ClvFitItemRequest(
                    features.Frequency,
                    features.RecencyDaysSinceFirst,
                    features.TenureDays,
                    features.MonetaryValue));
            }

            if (items.Count > maximumCustomers)
            {
                throw new ScoringServiceException(InsightsErrorCodes.ClvRefitTooManyCustomers);
            }

            after = batch[^1].ContactId;
            if (batch.Count < batchSize)
            {
                break;
            }
        }

        var repeatCustomers = items.Count(item => item.Frequency >= 1 && item.MonetaryValue > 0m);
        if (items.Count < refitOptions.Value.MinimumCustomers || repeatCustomers < refitOptions.Value.MinimumRepeatCustomers)
        {
            throw new ScoringServiceException(InsightsErrorCodes.ClvRefitInsufficientData);
        }

        var request = new ClvFitRequest(
            organizationId,
            scoringOptions.Value.ClvHorizonDays,
            refitOptions.Value.BootstrapReplicates,
            items);
        var response = await client.FitClvAsync(request, cancellationToken);
        var model = response.Model;
        var diagnostics = response.Diagnostics;
        if (model is null
            || diagnostics is null
            || model.Status != ScoringModelStatuses.Available
            || model.Kind != ScoreKinds.Clv
            || model.ModelName != ScoringModelNames.Clv
            || model.OrganizationId != organizationId)
        {
            throw new ScoringServiceException(InsightsErrorCodes.ClvRefitFailed);
        }

        var completedAt = timeProvider.GetUtcNow().UtcDateTime;
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await UpsertModelAsync(model, completedAt, cancellationToken);
        var completed = await dbContext.ClvRefitRuns
            .Where(row => row.Id == runId && row.Status == ClvRefitRunStatuses.Running)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.Status, ClvRefitRunStatuses.Completed)
                    .SetProperty(row => row.ModelVersion, model.Version)
                    .SetProperty(row => row.CustomersUsed, diagnostics.Customers)
                    .SetProperty(row => row.RepeatCustomersUsed, diagnostics.RepeatCustomers)
                    .SetProperty(row => row.CompletedAt, completedAt),
                cancellationToken);
        if (completed != 1)
        {
            // The run left running while this attempt worked: it is not this attempt's to complete.
            await transaction.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();
            return;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        dbContext.ChangeTracker.Clear();
    }

    private async Task UpsertModelAsync(ScoringModelEntryResponse model, DateTime syncedAt, CancellationToken cancellationToken)
    {
        var existing = await dbContext.ModelVersions
            .FirstOrDefaultAsync(row => row.ModelName == model.ModelName && row.Version == model.Version, cancellationToken);
        var target = existing ?? new ModelVersion { ModelName = model.ModelName, Version = model.Version };
        target.OrganizationId = tenantContext.OrganizationId;
        target.Kind = model.Kind;
        target.FeatureSchemaVersion = model.FeatureSchemaVersion;
        target.Provenance = model.Provenance;
        target.TrainedAt = ParseInstant(model.TrainedAt, syncedAt);
        target.Metrics = JsonSerializer.Serialize(model.Metrics);
        target.SegmentRules = SerializeRules(model.SegmentRules);
        target.Learner = model.Learner;
        target.IsServiceDefault = false;
        target.SyncedAt = syncedAt;
        target.IsAvailable = true;
        if (existing is null)
        {
            dbContext.ModelVersions.Add(target);
        }
    }

    /// <summary>Marks the run failed while it is still active. A run that already ended keeps its outcome.</summary>
    private async Task FailAsync(Guid runId, string code)
    {
        var completedAt = timeProvider.GetUtcNow().UtcDateTime;
        dbContext.ChangeTracker.Clear();
        await dbContext.ClvRefitRuns
            .Where(row => row.Id == runId && (row.Status == ClvRefitRunStatuses.Queued || row.Status == ClvRefitRunStatuses.Running))
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.Status, ClvRefitRunStatuses.Failed)
                    .SetProperty(row => row.ErrorCode, code)
                    .SetProperty(row => row.CompletedAt, completedAt),
                CancellationToken.None);
    }

    /// <summary>The training instant in UTC; an unreadable value falls back to the completion instant rather than failing the refit.</summary>
    private static DateTime ParseInstant(string text, DateTime fallback) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
            ? parsed.UtcDateTime
            : fallback;

    /// <summary>The segment thresholds as stored JSON; null when the model has none.</summary>
    private static string? SerializeRules(JsonElement? rules) =>
        rules is { } value && value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)
            ? JsonSerializer.Serialize(value)
            : null;
}
