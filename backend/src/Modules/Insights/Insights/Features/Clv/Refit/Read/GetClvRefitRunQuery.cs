using Mediator;
using Parley.Identity.Contracts.Authorization;
using Parley.Insights.Features.Clv.Refit.Shared;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Insights.Features.Clv.Refit.Read;

/// <summary>One CLV refit run of the organization, for polling its state after the start.</summary>
[RequiresPermission(Permissions.InsightsMlView)]
public sealed record GetClvRefitRunQuery(Guid RunId) : IRequest<Result<ClvRefitRunView>>;
