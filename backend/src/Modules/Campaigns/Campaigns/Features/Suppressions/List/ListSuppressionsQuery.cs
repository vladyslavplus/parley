using Mediator;
using Parley.Campaigns.Features.Suppressions.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Paging;
using Parley.SharedKernel.Results;

namespace Parley.Campaigns.Features.Suppressions.List;

/// <summary>Lists suppressions of the current organization, keyset-paged and narrowed by text or reason.</summary>
/// <param name="After">Cursor of the previous page, or null for the first page.</param>
/// <param name="Limit">Page size; clamped to the allowed range.</param>
/// <param name="Q">Text the normalized email must contain.</param>
/// <param name="Reason">Optional suppression reason filter.</param>
/// <param name="Sort">Sort field: <c>suppressed_at</c> (default) or <c>email</c>.</param>
/// <param name="Order">Sort direction: <c>desc</c> (default) or <c>asc</c>.</param>
[RequiresPermission(Permissions.CampaignsRead)]
public sealed record ListSuppressionsQuery(
    string? After,
    int? Limit,
    string? Q,
    string? Reason,
    string? Sort,
    string? Order) : IRequest<Result<KeysetCursorPage<SuppressionView>>>;
