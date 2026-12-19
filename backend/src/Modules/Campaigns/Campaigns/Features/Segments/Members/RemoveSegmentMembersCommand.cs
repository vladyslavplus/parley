using Mediator;
using Parley.Campaigns.Features.Segments.Shared;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Campaigns.Features.Segments.Members;

/// <summary>Removes contacts from the manual membership of a live segment.</summary>
/// <param name="SegmentId">Segment identifier.</param>
/// <param name="ContactIds">Contacts to remove; absent members count as unchanged.</param>
[RequiresPermission(Permissions.CampaignsManage)]
public sealed record RemoveSegmentMembersCommand(Guid SegmentId, IReadOnlyList<Guid> ContactIds) : IRequest<Result<SegmentMembersUpdateView>>;
