using Mediator;
using Parley.Identity.Contracts.Authorization;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Results;

namespace Parley.Insights.Features.Scoring.Evaluation;

/// <summary>The evaluation report of one model version, read from the scoring service.</summary>
[RequiresPermission(Permissions.InsightsMlView)]
public sealed record GetModelEvaluationQuery(string Version) : IRequest<Result<ModelEvaluationView>>;
