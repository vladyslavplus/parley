using Mediator;
using Parley.Identity.Contracts.Authorization;
using Parley.Insights.Features.Clv.Refit.Shared;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Insights.Features.Clv.Refit.Start;

/// <summary>
/// Queues a per-organization CLV refit on the organization's own anonymized order summaries. Answered at once with the
/// queued run; the fit runs in the background job. Refused when ML is off, a refit is already active, or the organization has
/// too few or too many customers for the configured limits.
/// </summary>
[RequiresPermission(Permissions.InsightsMlManage)]
public sealed record StartClvRefitCommand : IRequest<Result<ClvRefitRunView>>;
