using System.Text.Json;
using Hangfire;
using Hangfire.Common;
using Hangfire.Server;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Parley.Crm.Contracts.Errors;
using Parley.Crm.Contracts.Events;
using Parley.Crm.Domain.Activities;
using Parley.Crm.Domain.Contacts;
using Parley.Crm.Domain.Imports;
using Parley.Crm.Domain.Orders;
using Parley.Crm.Features.Orders.Shared;
using Parley.Crm.Options;
using Parley.Crm.Persistence;
using Parley.Crm.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.Identity.Contracts.Organizations;
using Parley.SharedKernel.BackgroundJobs;
using Parley.SharedKernel.Outbox.Publishing;
using Parley.SharedKernel.Tenancy.Abstractions;
using Parley.SharedKernel.Tenancy.Implementations;

namespace Parley.Crm.Imports;

/// <summary>
/// Processes one CSV import in bounded batches, saves progress per batch and applies each row
/// decision in the same transaction as its contact, order, timeline activity and outbox event.
/// A completed or expired import returns at once; a retry resumes after the persisted processed
/// row count without re-querying earlier batches and keeps the row running until the final attempt.
/// </summary>
public sealed class CrmImportJob(
    IMutableTenantContext tenantContext,
    JobCurrentUser jobUser,
    CrmDbContext dbContext,
    IDataScope dataScope,
    CrmImportStorage storage,
    CrmImportPlanBuilder planBuilder,
    IOptions<CrmImportOptions> importOptions,
    IOptions<CrmOrderOptions> orderOptions,
    IOrganizationCurrencyReader organizationCurrency,
    IModuleOutbox<CrmDbContext> outbox,
    TimeProvider timeProvider) : TenantBackgroundJob(tenantContext)
{
    private const string RetryCountParameterName = "RetryCount";

    private Guid _importId;
    private PerformContext? _performContext;

    /// <summary>Entry point enqueued by the scheduler.</summary>
    public Task ExecuteAsync(Guid organizationId, Guid importId, CancellationToken cancellationToken) =>
        ExecuteAsync(organizationId, importId, null, cancellationToken);

    /// <summary>Entry point executed by Hangfire, which injects <paramref name="performContext"/>.</summary>
    public Task ExecuteAsync(
        Guid organizationId,
        Guid importId,
        PerformContext? performContext,
        CancellationToken cancellationToken)
    {
        _importId = importId;
        _performContext = performContext;
        return ExecuteAsync(organizationId, cancellationToken);
    }

    protected override async Task RunAsync(CancellationToken cancellationToken)
    {
        var import = await dbContext.CrmImports.FirstOrDefaultAsync(row => row.Id == _importId, cancellationToken);
        var startNow = timeProvider.GetUtcNow();
        if (import is null
            || string.Equals(import.Status, CrmImportStatuses.Completed, StringComparison.Ordinal)
            || import.ExpiresAt <= startNow.UtcDateTime)
        {
            return;
        }

        var organizationId = import.OrganizationId;
        var requester = import.RequestedByUserId;
        import.Status = CrmImportStatuses.Running;
        await dbContext.SaveChangesAsync(cancellationToken);

        jobUser.Set(requester);
        try
        {
            var sourcePath = storage.PathFor(import.SourceFileName);
            if (!File.Exists(sourcePath))
            {
                await MarkFailedAsync(import, CrmErrorCodes.ImportSourceMissing, cancellationToken);
                return;
            }

            var csvText = await File.ReadAllTextAsync(sourcePath, cancellationToken);
            var mapping = JsonSerializer.Deserialize<Dictionary<string, string>>(import.ColumnMappingJson)
                ?? new Dictionary<string, string>(StringComparer.Ordinal);
            var planResult = await planBuilder.BuildAsync(
                import.Kind,
                csvText,
                import.Delimiter,
                mapping,
                import.DuplicateMode,
                cancellationToken);
            if (!planResult.IsSuccess)
            {
                var errorCode = planResult.Error!.FieldErrors?.FirstOrDefault()?.Code
                    ?? planResult.Error.Code;
                await MarkFailedAsync(import, errorCode, cancellationToken);
                return;
            }

            var plan = planResult.Value!;
            var rows = plan.Table.Rows;
            var isContactImport = string.Equals(import.Kind, CrmImportKinds.Contacts, StringComparison.Ordinal);
            var permission = isContactImport ? Permissions.ContactsWrite : Permissions.OrdersWrite;
            var scope = await dataScope.ForPermissionAsync(permission, cancellationToken);
            if (scope.Level == DataScopeLevel.None)
            {
                await MarkFailedAsync(import, CrmErrorCodes.ImportContactOutOfScope, cancellationToken);
                return;
            }

            string? currency = null;
            if (!isContactImport)
            {
                currency = await organizationCurrency.ReadAsync(cancellationToken);
                if (currency is null)
                {
                    await MarkFailedAsync(import, CrmErrorCodes.OrderCurrencyUnknown, cancellationToken);
                    return;
                }
            }

            var classifier = new CrmImportClassifier(plan, dbContext, scope, timeProvider, orderOptions);
            var errorEntries = new List<CrmImportErrorEntry>();
            var batchSize = importOptions.Value.BatchSize;
            var alreadyProcessed = Math.Min(import.ProcessedRows, rows.Count);
            for (var processedIndex = 0; processedIndex < alreadyProcessed; processedIndex += batchSize)
            {
                var processedCount = Math.Min(batchSize, alreadyProcessed - processedIndex);
                var priorBatch = new List<CsvRow>(processedCount);
                for (var offset = 0; offset < processedCount; offset++)
                {
                    priorBatch.Add(rows[processedIndex + offset]);
                }

                var priorDecisions = await classifier.ClassifyBatchAsync(priorBatch, track: false, cancellationToken);
                foreach (var decision in priorDecisions)
                {
                    if (string.Equals(decision.Action, CrmImportRowActions.Error, StringComparison.Ordinal))
                    {
                        AddErrors(errorEntries, decision);
                    }
                }
            }

            var currentIndex = alreadyProcessed;
            while (currentIndex < rows.Count)
            {
                var batchCount = Math.Min(batchSize, rows.Count - currentIndex);
                var batchRows = new List<CsvRow>(batchCount);
                for (var offset = 0; offset < batchCount; offset++)
                {
                    batchRows.Add(rows[currentIndex + offset]);
                }

                var decisions = await classifier.ClassifyBatchAsync(batchRows, track: true, cancellationToken);
                var latestOrderAt = new Dictionary<Guid, DateTime>();
                if (!isContactImport)
                {
                    latestOrderAt = await LoadLastOrderAtAsync(decisions, cancellationToken);
                }

                var created = 0;
                var updated = 0;
                var skipped = 0;
                var failed = 0;
                var batchNow = timeProvider.GetUtcNow();
                for (var offset = 0; offset < decisions.Count; offset++)
                {
                    var decision = decisions[offset];
                    if (string.Equals(decision.Action, CrmImportRowActions.Error, StringComparison.Ordinal))
                    {
                        failed++;
                        AddErrors(errorEntries, decision);
                        continue;
                    }

                    if (string.Equals(decision.Action, CrmImportRowActions.Skip, StringComparison.Ordinal))
                    {
                        skipped++;
                        continue;
                    }

                    if (isContactImport)
                    {
                        if (string.Equals(decision.Action, CrmImportRowActions.Create, StringComparison.Ordinal))
                        {
                            AddContact(decision, organizationId, requester, batchNow);
                            created++;
                        }
                        else
                        {
                            UpdateContact(decision);
                            updated++;
                        }
                    }
                    else
                    {
                        AddOrder(
                            decision,
                            organizationId,
                            requester,
                            currency!,
                            batchNow,
                            latestOrderAt);
                        created++;
                    }
                }

                currentIndex += batchCount;
                import.ProcessedRows = currentIndex;
                import.CreatedRows += created;
                import.UpdatedRows += updated;
                import.SkippedRows += skipped;
                import.FailedRows += failed;
                await dbContext.SaveChangesAsync(cancellationToken);
                dbContext.ChangeTracker.Clear();
                if (currentIndex < rows.Count)
                {
                    import = await dbContext.CrmImports.FirstAsync(row => row.Id == _importId, cancellationToken);
                }
            }

            import = await dbContext.CrmImports.FirstAsync(row => row.Id == _importId, cancellationToken);
            if (import.FailedRows > 0)
            {
                await WriteErrorReportAsync(import, errorEntries, cancellationToken);
            }
            else
            {
                import.ErrorReportFileName = null;
            }

            import.Status = CrmImportStatuses.Completed;
            import.ErrorCode = null;
            import.CompletedAt = timeProvider.GetUtcNow().UtcDateTime;
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            dbContext.ChangeTracker.Clear();
            var retryCount = _performContext?.GetJobParameter<int>(RetryCountParameterName) ?? int.MaxValue;
            var maxRetries = _performContext is null
                ? 0
                : JobFilterProviders.Providers
                    .GetFilters(_performContext.BackgroundJob.Job)
                    .Select(filter => filter.Instance)
                    .OfType<AutomaticRetryAttribute>()
                    .FirstOrDefault()?.Attempts ?? 0;
            if (_performContext is not null && retryCount < maxRetries)
            {
                await dbContext.CrmImports
                    .Where(row => row.Id == _importId)
                    .ExecuteUpdateAsync(
                        setters => setters
                            .SetProperty(row => row.Status, CrmImportStatuses.Running)
                            .SetProperty(row => row.ErrorCode, (string?)null),
                        CancellationToken.None);
                throw;
            }

            await dbContext.CrmImports
                .Where(row => row.Id == _importId)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(row => row.Status, CrmImportStatuses.Failed)
                        .SetProperty(row => row.ErrorCode, CrmErrorCodes.ImportProcessingFailed),
                    CancellationToken.None);
            throw;
        }
        finally
        {
            jobUser.Clear();
        }
    }

    private async Task<Dictionary<Guid, DateTime>> LoadLastOrderAtAsync(
        IReadOnlyList<CrmImportRowDecision> decisions,
        CancellationToken cancellationToken)
    {
        var contactIdSet = new HashSet<Guid>();
        foreach (var decision in decisions)
        {
            if (string.Equals(decision.Action, CrmImportRowActions.Create, StringComparison.Ordinal)
                && decision.OrderValues is { IsCancellation: false }
                && decision.Contact is { } contact)
            {
                contactIdSet.Add(contact.Id);
            }
        }

        var result = new Dictionary<Guid, DateTime>(contactIdSet.Count);
        if (contactIdSet.Count == 0)
        {
            return result;
        }

        var contactIds = contactIdSet.ToList();
        var rows = await dbContext.Orders.AsNoTracking()
            .Where(order => contactIds.Contains(order.ContactId)
                && !order.IsCancellation
                && order.Cancellation == null)
            .GroupBy(order => order.ContactId)
            .Select(group => new { ContactId = group.Key, OrderedAt = group.Max(order => order.OrderedAt) })
            .ToListAsync(cancellationToken);
        foreach (var row in rows)
        {
            result[row.ContactId] = row.OrderedAt;
        }

        return result;
    }

    private void AddContact(CrmImportRowDecision decision, Guid organizationId, Guid requester, DateTimeOffset now)
    {
        var values = decision.ContactValues!;
        var contact = new Contact
        {
            OrganizationId = organizationId,
            FirstName = values.FirstName,
            LastName = values.LastName,
            Email = values.Email,
            EmailNormalized = values.EmailNormalized,
            Phone = values.Phone,
            JobTitle = values.JobTitle,
            Country = values.Country,
            City = values.City,
            ExternalRef = values.ExternalRef,
            OwnerUserId = requester,
            Source = ContactSources.CsvImport,
            CustomFields = decision.CustomFieldsJson ?? CrmLimits.EmptyJsonObject,
        };
        dbContext.Contacts.Add(contact);
        dbContext.Activities.Add(new Activity
        {
            OrganizationId = organizationId,
            Type = ActivityTypes.ContactCreated,
            ContactId = contact.Id,
            ActorUserId = requester,
            OccurredAt = now.UtcDateTime,
        });
    }

    private static void UpdateContact(CrmImportRowDecision decision)
    {
        var contact = decision.Contact!;
        var values = decision.ContactValues!;
        contact.FirstName = values.FirstName;
        if (values.LastName is not null)
        {
            contact.LastName = values.LastName;
        }

        if (values.Email is not null)
        {
            contact.Email = values.Email;
            contact.EmailNormalized = values.EmailNormalized;
        }

        if (values.Phone is not null)
        {
            contact.Phone = values.Phone;
        }

        if (values.JobTitle is not null)
        {
            contact.JobTitle = values.JobTitle;
        }

        if (values.Country is not null)
        {
            contact.Country = values.Country;
        }

        if (values.City is not null)
        {
            contact.City = values.City;
        }

        if (values.ExternalRef is not null
            && string.Equals(contact.Source, ContactSources.CsvImport, StringComparison.Ordinal))
        {
            contact.ExternalRef = values.ExternalRef;
        }

        if (decision.CustomFieldsJson is not null)
        {
            contact.CustomFields = decision.CustomFieldsJson;
        }
    }

    private void AddOrder(
        CrmImportRowDecision decision,
        Guid organizationId,
        Guid requester,
        string currency,
        DateTimeOffset now,
        IReadOnlyDictionary<Guid, DateTime> latestOrderAtByContact)
    {
        var contact = decision.Contact!;
        var values = decision.OrderValues!;
        var order = new Order
        {
            OrganizationId = organizationId,
            ContactId = contact.Id,
            ExternalRef = values.ExternalRef,
            OrderedAt = values.OrderedAtUtc,
            TotalAmount = values.TotalAmount,
            Currency = currency,
            LineCount = values.LineCount,
            IsCancellation = values.IsCancellation,
            Source = OrderSources.CsvImport,
            CancelledOrderId = null,
        };
        dbContext.Orders.Add(order);
        dbContext.Activities.Add(new Activity
        {
            OrganizationId = organizationId,
            Type = ActivityTypes.OrderRecorded,
            ContactId = contact.Id,
            CompanyId = contact.CompanyId,
            ActorUserId = requester,
            Payload = OrderActivityPayload.For(order.ExternalRef, order.TotalAmount, order.Currency, order.IsCancellation),
            OccurredAt = order.OrderedAt,
        });
        outbox.Add(new OrderRecorded
        {
            OrderId = order.Id,
            ContactId = contact.Id,
            OrderedAt = OrderViews.AsUtc(order.OrderedAt),
            TotalAmount = order.TotalAmount,
            Currency = order.Currency,
            IsCancellation = order.IsCancellation,
            CancelledOrderId = null,
            Source = order.Source,
            OccurredAt = now,
        });

        if (!order.IsCancellation)
        {
            var databaseLastOrderAt = latestOrderAtByContact.TryGetValue(contact.Id, out var stored)
                ? stored
                : (DateTime?)null;
            contact.LastOrderAt = OrderLastOrderAt.Including(
                Later(databaseLastOrderAt, contact.LastOrderAt),
                order.OrderedAt);
            dbContext.Entry(contact).Property(property => property.LastOrderAt).IsModified = true;
        }
    }

    private static DateTime? Later(DateTime? left, DateTime? right)
    {
        if (left is null)
        {
            return right;
        }

        if (right is null)
        {
            return left;
        }

        return left.Value >= right.Value ? left : right;
    }

    private async Task WriteErrorReportAsync(
        CrmImport import,
        IReadOnlyList<CrmImportErrorEntry> errorEntries,
        CancellationToken cancellationToken)
    {
        var fileName = CrmImportFiles.ErrorFileNameFor(import.Id);
        var path = storage.PathFor(fileName);
        Directory.CreateDirectory(storage.Root);
        var temporary = path + CrmImportStorage.TemporaryExtension;
        await CrmImportErrorReportCsv.WriteAsync(temporary, errorEntries, import.Culture, cancellationToken);
        File.Move(temporary, path, overwrite: true);
        import.ErrorReportFileName = fileName;
    }

    private static void AddErrors(ICollection<CrmImportErrorEntry> errorEntries, CrmImportRowDecision decision)
    {
        foreach (var error in decision.Errors)
        {
            errorEntries.Add(new CrmImportErrorEntry(decision.RowNumber, error.Field, error.Code, decision.Identifier));
        }
    }

    private async Task MarkFailedAsync(CrmImport import, string errorCode, CancellationToken cancellationToken)
    {
        import.Status = CrmImportStatuses.Failed;
        import.ErrorCode = errorCode;
        import.CompletedAt = timeProvider.GetUtcNow().UtcDateTime;
        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
