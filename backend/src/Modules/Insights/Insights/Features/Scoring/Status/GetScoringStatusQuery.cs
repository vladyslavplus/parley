using Mediator;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Insights.Features.Scoring.Status;

/// <summary>Reads the freshness and scheduled scoring status of the current organization without exposing score values.</summary>
[RequiresPermission(Permissions.InsightsView)]
public sealed record GetScoringStatusQuery : IRequest<Result<ScoringStatusView>>;
