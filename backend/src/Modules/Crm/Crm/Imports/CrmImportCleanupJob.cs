using Microsoft.EntityFrameworkCore;
using Parley.Crm.Persistence;
using Parley.Crm.Shared;
using Parley.SharedKernel.BackgroundJobs;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Crm.Imports;

/// <summary>
/// Recurring sweep of expired imports: deletes each source and error report file, then its row,
/// in batches. It is platform-wide and idempotent: a file or row already gone is skipped, and a
/// failed file delete keeps the row so the next pass retries it.
/// </summary>
public sealed class CrmImportCleanupJob(
    IMutableTenantContext tenantContext,
    CrmDbContext dbContext,
    CrmImportStorage storage,
    TimeProvider timeProvider) : TenantBackgroundJob(tenantContext)
{
    protected override bool PlatformWide => true;

    protected override async Task RunAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var expired = await dbContext.CrmImports.IgnoreQueryFilters()
                .Where(import => import.ExpiresAt <= now)
                .OrderBy(import => import.ExpiresAt)
                .ThenBy(import => import.Id)
                .Take(CrmLimits.ImportCleanupBatchSize)
                .Select(import => new { import.Id, import.SourceFileName, import.ErrorReportFileName })
                .ToListAsync(cancellationToken);
            if (expired.Count == 0)
            {
                return;
            }

            foreach (var import in expired)
            {
                DeleteIfExists(storage.PathFor(import.SourceFileName));
                if (import.ErrorReportFileName is not null)
                {
                    DeleteIfExists(storage.PathFor(import.ErrorReportFileName));
                }
            }

            var removed = expired.Select(import => import.Id).ToList();
            await dbContext.CrmImports.IgnoreQueryFilters()
                .Where(import => removed.Contains(import.Id))
                .ExecuteDeleteAsync(cancellationToken);
            if (expired.Count < CrmLimits.ImportCleanupBatchSize)
            {
                return;
            }
        }
    }

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}
