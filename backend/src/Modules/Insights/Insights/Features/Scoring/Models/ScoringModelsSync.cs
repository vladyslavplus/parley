using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Parley.Insights.Domain.Ml;
using Parley.Insights.Features.Scoring.Client;
using Parley.Insights.Persistence;

namespace Parley.Insights.Features.Scoring.Models;

/// <summary>
/// Upserts every model the scoring service reports as available into <c>model_versions</c>. A row the last successful sync
/// did not report becomes unavailable: it stays in the registry as history, but the resolver never pins it and the admin
/// cannot activate it. Used by the scheduled sync, by the sync that a run start queues when no model is known, and by the
/// admin refresh. Throws <see cref="ScoringServiceException"/> when the service cannot answer; the caller decides whether
/// that is a log line or a failed request.
/// </summary>
public sealed class ScoringModelsSync(ScoringServiceClient client, InsightsDbContext dbContext, TimeProvider timeProvider)
{
    /// <summary>Syncs the registry and returns the number of available models the service reported.</summary>
    public async Task<int> SyncAsync(CancellationToken cancellationToken)
    {
        // The call runs before any write: a service that cannot answer leaves the last successful registry as it was.
        var response = await client.ReadModelsAsync(cancellationToken);
        var syncedAt = timeProvider.GetUtcNow().UtcDateTime;
        var available = response.Models.Where(entry => entry.Status == ScoringModelStatuses.Available).ToList();

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        // The bulk updates bypass the tracker. Every row is reset first, so a version the service no longer reports as its
        // default loses the flag, and a row it no longer reports loses availability.
        await dbContext.ModelVersions
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.IsAvailable, false), cancellationToken);
        await dbContext.ModelVersions
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.IsServiceDefault, false), cancellationToken);
        dbContext.ChangeTracker.Clear();

        foreach (var entry in available)
        {
            var existing = await dbContext.ModelVersions
                .FirstOrDefaultAsync(row => row.ModelName == entry.ModelName && row.Version == entry.Version, cancellationToken);
            var target = existing ?? new ModelVersion { ModelName = entry.ModelName, Version = entry.Version };
            target.OrganizationId = entry.OrganizationId;
            target.Kind = entry.Kind;
            target.FeatureSchemaVersion = entry.FeatureSchemaVersion;
            target.Provenance = entry.Provenance;
            target.TrainedAt = ParseInstant(entry.TrainedAt, syncedAt);
            target.Metrics = JsonSerializer.Serialize(entry.Metrics);
            target.SegmentRules = SerializeRules(entry.SegmentRules);
            target.Learner = entry.Learner;
            target.IsServiceDefault = entry.IsDefault && entry.OrganizationId is null;
            target.SyncedAt = syncedAt;
            target.IsAvailable = true;
            if (existing is null)
            {
                dbContext.ModelVersions.Add(target);
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return available.Count;
    }

    /// <summary>The training instant in UTC; an unreadable value falls back to the sync instant rather than failing the sync.</summary>
    private static DateTime ParseInstant(string text, DateTime fallback) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
            ? parsed.UtcDateTime
            : fallback;

    /// <summary>
    /// The segment thresholds of an uplift manifest as stored JSON. An absent field, a null, or a model without the rules
    /// stores nothing: an older service must not fail the sync.
    /// </summary>
    private static string? SerializeRules(JsonElement? rules) =>
        rules is { } value && value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)
            ? JsonSerializer.Serialize(value)
            : null;
}
