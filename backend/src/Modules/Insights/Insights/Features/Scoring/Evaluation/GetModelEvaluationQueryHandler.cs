using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Parley.Insights.Contracts.Errors;
using Parley.Insights.Features.Scoring.Client;
using Parley.Insights.Features.Scoring.Shared;
using Parley.Insights.Options;
using Parley.Insights.Persistence;
using Parley.SharedKernel.Results;

namespace Parley.Insights.Features.Scoring.Evaluation;

/// <summary>
/// Reads the evaluation of a visible model version from the scoring service and caches a found answer per version for the
/// configured number of seconds. A version not visible to the organization, one the service does not know, or one without an
/// evaluation, is a not-found failure and is never cached, so a model trained later shows up at once. Any other service failure
/// keeps its stable code and is not cached.
/// </summary>
public sealed class GetModelEvaluationQueryHandler(
    ScoringServiceClient client,
    InsightsDbContext dbContext,
    IMemoryCache cache,
    IOptions<InsightsScoringOptions> options) : IRequestHandler<GetModelEvaluationQuery, Result<ModelEvaluationView>>
{
    public async ValueTask<Result<ModelEvaluationView>> Handle(GetModelEvaluationQuery query, CancellationToken cancellationToken)
    {
        var visible = await dbContext.ModelVersions.AsNoTracking()
            .VisibleTo(dbContext.TenantContext.OrganizationId)
            .AnyAsync(model => model.Version == query.Version, cancellationToken);
        if (!visible)
        {
            return Result<ModelEvaluationView>.Failure(Error.NotFound(InsightsErrorCodes.ScoringEvaluationNotFound));
        }

        var key = ModelEvaluationCacheKeys.For(query.Version);
        if (cache.TryGetValue(key, out ModelEvaluationView? cached) && cached is not null)
        {
            return Result<ModelEvaluationView>.Success(cached);
        }

        try
        {
            var response = await client.ReadEvaluationAsync(query.Version, cancellationToken);
            var view = ModelEvaluationMapper.ToView(response);
            cache.Set(key, view, TimeSpan.FromSeconds(options.Value.EvaluationCacheSeconds));
            return Result<ModelEvaluationView>.Success(view);
        }
        catch (ScoringServiceException exception) when (exception.Code == InsightsErrorCodes.ScoringModelUnavailable)
        {
            return Result<ModelEvaluationView>.Failure(Error.NotFound(InsightsErrorCodes.ScoringEvaluationNotFound));
        }
        catch (ScoringServiceException exception)
        {
            return Result<ModelEvaluationView>.Failure(Error.Failure(exception.Code));
        }
    }
}
