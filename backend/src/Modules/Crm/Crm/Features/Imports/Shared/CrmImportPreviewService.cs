using Microsoft.Extensions.Options;
using Parley.Crm.Domain.Imports;
using Parley.Crm.Imports;
using Parley.Crm.Options;
using Parley.Crm.Persistence;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Crm.Features.Imports.Shared;

/// <summary>
/// Runs the shared import classifier read-only over every CSV row and builds the preview view:
/// counts, sampled rows with localized summaries and sampled localized row errors.
/// </summary>
public sealed class CrmImportPreviewService(
    CrmImportPlanBuilder planBuilder,
    CrmDbContext dbContext,
    IDataScope dataScope,
    TimeProvider timeProvider,
    IOptions<CrmImportOptions> importOptions,
    IOptions<CrmOrderOptions> orderOptions)
{
    public async Task<Result<CrmImportPreviewView>> PreviewAsync(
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
            return Result<CrmImportPreviewView>.Failure(planResult.Error!);
        }

        var plan = planResult.Value!;
        var permission = string.Equals(kind, CrmImportKinds.Contacts, StringComparison.Ordinal)
            ? Permissions.ContactsWrite
            : Permissions.OrdersWrite;
        var scope = await dataScope.ForPermissionAsync(permission, cancellationToken);
        var classifier = new CrmImportClassifier(plan, dbContext, scope, timeProvider, orderOptions);
        var culture = CrmImportErrorTexts.CurrentCultureName();
        var sampleRows = new List<CrmImportPreviewSampleRowView>();
        var errors = new List<CrmImportPreviewErrorView>();
        var createRows = 0;
        var updateRows = 0;
        var duplicateRows = 0;
        var invalidRows = 0;
        var totalErrors = 0;
        var rows = plan.Table.Rows;
        var batchSize = importOptions.Value.BatchSize;
        for (var start = 0; start < rows.Count; start += batchSize)
        {
            var count = Math.Min(batchSize, rows.Count - start);
            var chunk = new List<CsvRow>(count);
            for (var offset = 0; offset < count; offset++)
            {
                chunk.Add(rows[start + offset]);
            }

            var decisions = await classifier.ClassifyBatchAsync(chunk, track: false, cancellationToken);
            for (var index = 0; index < decisions.Count; index++)
            {
                var decision = decisions[index];
                switch (decision.Action)
                {
                    case CrmImportRowActions.Create:
                        createRows++;
                        break;
                    case CrmImportRowActions.Update:
                        updateRows++;
                        break;
                    case CrmImportRowActions.Skip:
                        duplicateRows++;
                        break;
                    default:
                        invalidRows++;
                        break;
                }

                if (sampleRows.Count < importOptions.Value.PreviewSampleRows)
                {
                    sampleRows.Add(new CrmImportPreviewSampleRowView(
                        decision.RowNumber,
                        decision.Action,
                        decision.Identifier,
                        CrmImportErrorTexts.Get(SummaryKeyFor(decision.Action), culture),
                        plan.ReadValues(chunk[index])));
                }

                if (string.Equals(decision.Action, CrmImportRowActions.Error, StringComparison.Ordinal))
                {
                    foreach (var error in decision.Errors)
                    {
                        totalErrors++;
                        if (errors.Count < importOptions.Value.PreviewMaxErrors)
                        {
                            errors.Add(new CrmImportPreviewErrorView(
                                decision.RowNumber,
                                error.Field,
                                error.Code,
                                CrmImportErrorTexts.Get(error.Code, culture),
                                decision.Identifier));
                        }
                    }
                }
            }
        }

        var totalRows = plan.Table.Rows.Count;
        return Result<CrmImportPreviewView>.Success(new CrmImportPreviewView(
            kind,
            totalRows,
            totalRows - invalidRows,
            createRows,
            updateRows,
            duplicateRows,
            invalidRows,
            totalErrors > importOptions.Value.PreviewMaxErrors,
            sampleRows,
            errors));
    }

    private static string SummaryKeyFor(string action) => action switch
    {
        CrmImportRowActions.Create => CrmImportTextKeys.SummaryCreate,
        CrmImportRowActions.Update => CrmImportTextKeys.SummaryUpdate,
        CrmImportRowActions.Skip => CrmImportTextKeys.SummarySkip,
        _ => CrmImportTextKeys.SummaryError,
    };
}
