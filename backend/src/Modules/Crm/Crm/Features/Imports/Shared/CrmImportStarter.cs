using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Parley.Crm.Contracts.Audit;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Domain.Imports;
using Parley.Crm.Imports;
using Parley.Crm.Options;
using Parley.Crm.Persistence;
using Parley.SharedKernel.Outbox.Audit;
using Parley.SharedKernel.Outbox.Publishing;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Tenancy.Abstractions;

namespace Parley.Crm.Features.Imports.Shared;

/// <summary>
/// Validates a start request, writes the source CSV atomically, stores the import row and its
/// audit event in one commit and queues the background job. An enqueue failure marks the row
/// failed, removes the source file and returns a stable error.
/// </summary>
public sealed class CrmImportStarter(
    CrmImportPlanBuilder planBuilder,
    CrmDbContext dbContext,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    CrmImportStorage storage,
    CrmImportScheduler scheduler,
    IModuleOutbox<CrmDbContext> outbox,
    TimeProvider timeProvider,
    IOptions<CrmImportOptions> options)
{
    public async Task<Result<CrmImportView>> StartAsync(
        string kind,
        CrmImportRequestInput input,
        CancellationToken cancellationToken)
    {
        var planResult = await planBuilder.BuildAsync(
            kind,
            input.CsvText,
            input.Delimiter,
            input.ColumnMapping,
            input.DuplicateMode,
            cancellationToken);
        if (!planResult.IsSuccess)
        {
            return Result<CrmImportView>.Failure(planResult.Error!);
        }

        var plan = planResult.Value!;
        var now = timeProvider.GetUtcNow();
        var requester = currentUser.RequireUserId();
        var organizationId = tenantContext.OrganizationId;
        var import = new CrmImport(
            organizationId,
            requester,
            kind,
            plan.DuplicateMode,
            plan.Delimiter,
            CrmImportErrorTexts.CurrentCultureName(),
            JsonSerializer.Serialize(plan.ColumnMapping),
            plan.Table.Rows.Count,
            now.UtcDateTime.Add(options.Value.FileLifetime));
        var sourceFileName = CrmImportFiles.SourceFileNameFor(import.Id);
        import.SourceFileName = sourceFileName;
        var path = storage.PathFor(sourceFileName);
        Directory.CreateDirectory(storage.Root);
        var temporary = path + CrmImportStorage.TemporaryExtension;
        try
        {
            await File.WriteAllTextAsync(temporary, input.CsvText!, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellationToken);
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            TryDelete(path);
            TryDelete(temporary);
            return Result<CrmImportView>.Failure(Error.Failure(CrmErrorCodes.ImportFileFailed));
        }

        dbContext.CrmImports.Add(import);
        var auditAction = string.Equals(kind, CrmImportKinds.Contacts, StringComparison.Ordinal)
            ? CrmAuditActions.ContactsImported
            : CrmAuditActions.OrdersImported;
        outbox.AddAuditRecorded(requester, organizationId, auditAction, timeProvider, CrmAuditTargetTypes.CrmImport, import.Id);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            TryDelete(path);
            throw;
        }

        try
        {
            scheduler.Schedule(organizationId, import.Id);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await dbContext.CrmImports
                .Where(row => row.Id == import.Id)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(row => row.Status, CrmImportStatuses.Failed)
                        .SetProperty(row => row.ErrorCode, CrmErrorCodes.ImportEnqueueFailed)
                        .SetProperty(row => row.CompletedAt, timeProvider.GetUtcNow().UtcDateTime),
                    CancellationToken.None);
            TryDelete(path);
            return Result<CrmImportView>.Failure(Error.Failure(CrmErrorCodes.ImportEnqueueFailed));
        }

        return Result<CrmImportView>.Success(CrmImportViews.ToView(import, now.UtcDateTime));
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The cleanup sweep removes a leftover file after expiry.
        }
    }
}
