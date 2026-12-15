using Microsoft.EntityFrameworkCore;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Domain.Imports;
using Parley.Crm.Imports;
using Parley.Crm.Persistence;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Crm.Features.Imports.Shared;

/// <summary>Requester-only reads of one import row and its error report.</summary>
public static class CrmImportLookup
{
    public static async Task<Result<CrmImportView>> GetAsync(
        CrmDbContext dbContext,
        ICurrentUser currentUser,
        TimeProvider timeProvider,
        Guid id,
        string kind,
        CancellationToken cancellationToken)
    {
        var requester = currentUser.RequireUserId();
        var import = await dbContext.CrmImports.AsNoTracking()
            .FirstOrDefaultAsync(
                row => row.Id == id && row.RequestedByUserId == requester && row.Kind == kind,
                cancellationToken);
        if (import is null)
        {
            return Result<CrmImportView>.Failure(Error.NotFound(CrmErrorCodes.ImportNotFound));
        }

        return Result<CrmImportView>.Success(CrmImportViews.ToView(import, timeProvider.GetUtcNow().UtcDateTime));
    }

    public static async Task<Result<CrmImportFile>> DownloadAsync(
        CrmDbContext dbContext,
        ICurrentUser currentUser,
        CrmImportStorage storage,
        TimeProvider timeProvider,
        Guid id,
        string kind,
        CancellationToken cancellationToken)
    {
        var requester = currentUser.RequireUserId();
        var import = await dbContext.CrmImports.AsNoTracking()
            .FirstOrDefaultAsync(
                row => row.Id == id && row.RequestedByUserId == requester && row.Kind == kind,
                cancellationToken);
        if (import is null)
        {
            return Result<CrmImportFile>.Failure(Error.NotFound(CrmErrorCodes.ImportNotFound));
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (import.ExpiresAt <= now)
        {
            return Result<CrmImportFile>.Failure(Error.NotFound(CrmErrorCodes.ImportExpired));
        }

        if (import.Status is CrmImportStatuses.Queued or CrmImportStatuses.Running)
        {
            return Result<CrmImportFile>.Failure(Error.Conflict(CrmErrorCodes.ImportNotReady));
        }

        if (import.ErrorReportFileName is null)
        {
            return Result<CrmImportFile>.Failure(Error.NotFound(CrmErrorCodes.ImportErrorsNotFound));
        }

        var path = storage.PathFor(import.ErrorReportFileName);
        if (!File.Exists(path))
        {
            return Result<CrmImportFile>.Failure(Error.NotFound(CrmErrorCodes.ImportErrorsNotFound));
        }

        return Result<CrmImportFile>.Success(new CrmImportFile(path, CrmImportFiles.ErrorDownloadName));
    }
}
