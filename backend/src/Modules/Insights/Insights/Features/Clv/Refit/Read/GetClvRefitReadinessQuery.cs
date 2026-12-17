using Mediator;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Insights.Features.Clv.Refit.Read;

/// <summary>Whether the organization can start a CLV refit now, with its customer counts and latest run.</summary>
[RequiresPermission(Permissions.InsightsMlView)]
public sealed record GetClvRefitReadinessQuery : IRequest<Result<ClvRefitReadinessView>>;
