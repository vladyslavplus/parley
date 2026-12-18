using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Parley.Campaigns.Persistence;
using Parley.SharedKernel.BackgroundJobs;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Campaigns.Features.Campaigns.Schedule;

/// <summary>
/// Recurring platform-wide sweep that starts ready campaigns whose planned send instant is due. Each campaign runs in a
/// fresh scope with its own organization, so the tenant filter and the outbox row carry that organization. The transition
/// is guarded by the ready state and the due instant, so a repeated sweep changes nothing.
/// </summary>
public sealed class CampaignScheduleSweepJob(
    IMutableTenantContext tenantContext,
    CampaignsDbContext dbContext,
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<CampaignScheduleSweepJob> logger) : TenantBackgroundJob(tenantContext)
{
    protected override bool PlatformWide => true;

    protected override async Task RunAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var due = await dbContext.Database
            .SqlQuery<CampaignScheduleCandidate>(CampaignScheduleSweepSql.Due(now))
            .ToListAsync(cancellationToken);

        foreach (var candidate in due)
        {
            using var scope = scopeFactory.CreateScope();
            var scopedTenant = scope.ServiceProvider.GetRequiredService<IMutableTenantContext>();
            scopedTenant.Set(candidate.OrganizationId);
            try
            {
                await scope.ServiceProvider
                    .GetRequiredService<CampaignScheduledStarter>()
                    .StartDueAsync(candidate.CampaignId, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(
                    exception,
                    "Scheduled campaign start failed for campaign {CampaignId} of organization {OrganizationId}.",
                    candidate.CampaignId,
                    candidate.OrganizationId);
            }
            finally
            {
                scopedTenant.Clear();
            }
        }
    }
}
