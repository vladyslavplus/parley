using System.Linq.Expressions;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Parley.Campaigns.Domain.Suppressions;
using Parley.Campaigns.Features.Suppressions.Shared;
using Parley.Campaigns.Persistence;
using Parley.SharedKernel.Errors;
using Parley.SharedKernel.Paging;
using Parley.SharedKernel.Results;
using Parley.SharedKernel.Search;

namespace Parley.Campaigns.Features.Suppressions.List;

/// <summary>
/// Reads one keyset page of the suppressions of the current organization. The tenant filter is the database
/// context's global filter, so another organization's suppressions never appear.
/// </summary>
public sealed class ListSuppressionsQueryHandler(CampaignsDbContext dbContext)
    : IRequestHandler<ListSuppressionsQuery, Result<KeysetCursorPage<SuppressionView>>>
{
    private static readonly Expression<Func<Suppression, SuppressionView>> ViewProjection = suppression => new SuppressionView(
        suppression.Id,
        suppression.ContactId,
        suppression.EmailNormalized,
        suppression.Reason,
        suppression.SuppressedAt);

    public async ValueTask<Result<KeysetCursorPage<SuppressionView>>> Handle(
        ListSuppressionsQuery query,
        CancellationToken cancellationToken)
    {
        var limit = PageLimits.Resolve(query.Limit);
        var descending = SortDirections.IsDescending(query.Order, defaultDescending: true);
        KeysetCursor? cursor = null;
        if (query.After is not null && !KeysetCursor.TryDecode(query.After, out cursor))
        {
            return Invalid();
        }

        var suppressions = Filter(dbContext.Suppressions.AsNoTracking(), query);
        var page = query.Sort == SuppressionListSortFields.Email
            ? await KeysetPages.ReadAsync(
                suppressions,
                cursor,
                SuppressionListSortFields.Email,
                suppression => suppression.EmailNormalized,
                suppression => suppression.Id,
                ViewProjection,
                view => view.Email,
                view => view.Id,
                KeysetOrdering.ParseText,
                KeysetOrdering.FormatText,
                descending,
                limit,
                cancellationToken)
            : await KeysetPages.ReadAsync(
                suppressions,
                cursor,
                SuppressionListSortFields.SuppressedAt,
                suppression => suppression.SuppressedAt,
                suppression => suppression.Id,
                ViewProjection,
                view => view.SuppressedAt,
                view => view.Id,
                KeysetOrdering.ParseTimestamp,
                value => KeysetOrdering.FormatTimestamp(value),
                descending,
                limit,
                cancellationToken);

        return page is null
            ? Invalid()
            : Result<KeysetCursorPage<SuppressionView>>.Success(page);
    }

    private static IQueryable<Suppression> Filter(IQueryable<Suppression> suppressions, ListSuppressionsQuery query)
    {
        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            var pattern = LikePattern.Contains(query.Q);
            suppressions = suppressions.Where(suppression => EF.Functions.ILike(suppression.EmailNormalized, pattern));
        }

        if (!string.IsNullOrEmpty(query.Reason))
        {
            suppressions = suppressions.Where(suppression => suppression.Reason == query.Reason);
        }

        return suppressions;
    }

    private static Result<KeysetCursorPage<SuppressionView>> Invalid() =>
        Result<KeysetCursorPage<SuppressionView>>.Failure(Error.Validation(ErrorCodes.ValidationFailed));
}
