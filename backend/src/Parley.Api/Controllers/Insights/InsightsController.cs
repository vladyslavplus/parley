using System.Text.Json;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using Parley.Api.Controllers.Common;
using Parley.Api.Controllers.Insights.Requests;
using Parley.Api.Localization;
using Parley.Identity.Contracts.Authorization;
using Parley.Insights.Contracts.Errors;
using Parley.Insights.Features.Clv.Refit.Read;
using Parley.Insights.Features.Clv.Refit.Shared;
using Parley.Insights.Features.Clv.Refit.Start;
using Parley.Insights.Features.MlSettings.Get;
using Parley.Insights.Features.MlSettings.Shared;
using Parley.Insights.Features.MlSettings.Update;
using Parley.Insights.Features.Priority.List;
using Parley.Insights.Features.Priority.Segments;
using Parley.Insights.Features.Priority.Shared;
using Parley.Insights.Features.Rfm.Segments;
using Parley.Insights.Features.Scores.Read;
using Parley.Insights.Features.Scoring.Evaluation;
using Parley.Insights.Features.Scoring.Models;
using Parley.Insights.Features.Scoring.Read;
using Parley.Insights.Features.Scoring.Shared;
using Parley.Insights.Features.Scoring.Start;
using Parley.Insights.Features.Scoring.Status;
using Parley.Insights.Shared;
using Parley.SharedKernel.Authorization;
using Parley.SharedKernel.Errors;
using Parley.SharedKernel.Results;

namespace Parley.Api.Controllers.Insights;

/// <summary>
/// Insights: the priority list, the RFM segments, the ML switch, the scoring runs, the model registry and the scores of a
/// contact. Scoring never runs in a request: a run is queued here and scored by its job. Only the model evaluation read goes to
/// the scoring service from a request, and its answer is cached.
/// </summary>
public sealed class InsightsController(IMediator mediator, ErrorTextLocalizer errorTexts) : ApiControllerBase(errorTexts)
{
    [HttpGet(InsightsRoutes.Priority)]
    [RequiresPermission(Permissions.InsightsView)]
    [ProducesResponseType<PriorityListPageView>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Priority(
        [FromQuery] string? after,
        [FromQuery] int? limit,
        [FromQuery] string? segment,
        [FromQuery] string? upliftSegment,
        CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new ListPriorityQuery(after, limit, segment, upliftSegment), cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpGet(InsightsRoutes.PrioritySegments)]
    [RequiresPermission(Permissions.InsightsView)]
    [EndpointDescription(
        "Counts of both segment taxonomies around the latest priority list: for each segment, how many of its contacts are "
        + "on the day's list and how many exist in the caller's scope. The totals come from the latest RFM snapshot and the "
        + "latest uplift scores, and the response names the days they use.")]
    [ProducesResponseType<PrioritySegmentCountsView>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> PrioritySegments(CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new GetPrioritySegmentCountsQuery(), cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpGet(InsightsRoutes.RfmSegments)]
    [RequiresPermission(Permissions.InsightsView)]
    [EndpointDescription(
        "Counts of the RFM segments on the latest complete day. Segments are relative to the organization's own customers: "
        + "a segment says where a contact stands among that organization's buyers. With fewer than five buyers the tiers are coarse.")]
    [ProducesResponseType<IReadOnlyList<RfmSegmentCountView>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> RfmSegments(CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new ListRfmSegmentsQuery(), cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpGet(InsightsRoutes.MlSettings)]
    [RequiresPermission(Permissions.InsightsMlManage)]
    [ProducesResponseType<MlSettingsView>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetMlSettings(CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new GetMlSettingsQuery(), cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpPut(InsightsRoutes.MlSettings)]
    [RequiresPermission(Permissions.InsightsMlManage)]
    [ProducesResponseType<MlSettingsView>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateMlSettings([FromBody] MlSettingsRequest? request, CancellationToken cancellationToken)
    {
        if (request?.MlEnabled is not { } mlEnabled)
        {
            return Problem(Error.Validation(ErrorCodes.ValidationFailed));
        }

        if (!TryReadUpliftChange(request.ActiveUpliftVersion, out var upliftChange))
        {
            return Problem(Error.Validation(ErrorCodes.ValidationFailed));
        }

        if (!TryReadClvChange(request.ActiveClvVersion, out var clvChange))
        {
            return Problem(Error.Validation(ErrorCodes.ValidationFailed));
        }

        if (request.ContactCost is { } contactCost && !IsValidContactCost(contactCost))
        {
            return Problem(Error.Validation(InsightsErrorCodes.MlSettingsContactCostInvalid));
        }

        if (!TryReadConversionValueChange(request.DefaultConversionValue, out var conversionValueChange))
        {
            return Problem(Error.Validation(InsightsErrorCodes.MlSettingsConversionValueInvalid));
        }

        var result = await mediator.Send(
            new UpdateMlSettingsCommand(
                mlEnabled,
                request.Version ?? 0,
                upliftChange,
                clvChange,
                request.ContactCost,
                conversionValueChange),
            cancellationToken);
        return FromResult(result, Ok);
    }

    /// <summary>Reads the optional uplift choice: an absent value keeps the stored one, null resets it, a string selects that version.</summary>
    private static bool TryReadUpliftChange(JsonElement value, out ActiveUpliftChange? change)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Undefined:
                change = null;
                return true;
            case JsonValueKind.Null:
                change = new ActiveUpliftChange(null);
                return true;
            case JsonValueKind.String:
                change = new ActiveUpliftChange(value.GetString());
                return true;
            default:
                change = null;
                return false;
        }
    }

    /// <summary>Reads the optional CLV choice: an absent value keeps the stored one, null resets it, a string selects that version.</summary>
    private static bool TryReadClvChange(JsonElement value, out ActiveClvChange? change)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Undefined:
                change = null;
                return true;
            case JsonValueKind.Null:
                change = new ActiveClvChange(null);
                return true;
            case JsonValueKind.String:
                change = new ActiveClvChange(value.GetString());
                return true;
            default:
                change = null;
                return false;
        }
    }

    /// <summary>Reads the optional default conversion value: absent keeps it, null clears it, a positive number sets it.</summary>
    private static bool TryReadConversionValueChange(JsonElement value, out DefaultConversionValueChange? change)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Undefined:
                change = null;
                return true;
            case JsonValueKind.Null:
                change = new DefaultConversionValueChange(null);
                return true;
            case JsonValueKind.Number when value.TryGetDecimal(out var number) && IsValidConversionValue(number):
                change = new DefaultConversionValueChange(number);
                return true;
            default:
                change = null;
                return false;
        }
    }

    private static bool IsValidContactCost(decimal value) =>
        value is >= 0m and <= InsightsLimits.MaximumEconomicAmount
        && decimal.Round(value, InsightsLimits.EconomicDecimalPlaces) == value;

    private static bool IsValidConversionValue(decimal value) =>
        value is > 0m and <= InsightsLimits.MaximumEconomicAmount
        && decimal.Round(value, InsightsLimits.EconomicDecimalPlaces) == value;

    [HttpPost(InsightsRoutes.ModelsSync)]
    [RequiresPermission(Permissions.InsightsMlManage)]
    [ProducesResponseType<ScoringModelsSyncView>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> SyncModels(CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new SyncScoringModelsCommand(), cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpPost(InsightsRoutes.ScoringRuns)]
    [RequiresPermission(Permissions.InsightsMlRun)]
    [ProducesResponseType<ScoringRunView>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> StartScoringRun([FromBody] ScoringRunRequest? request, CancellationToken cancellationToken)
    {
        if (request?.Kind is not { Length: > 0 } kind)
        {
            return Problem(Error.Validation(ErrorCodes.ValidationFailed));
        }

        var result = await mediator.Send(new StartScoringRunCommand(kind), cancellationToken);
        return FromResult(result, value => Accepted(value));
    }

    [HttpGet(InsightsRoutes.ScoringRun)]
    [RequiresPermission(Permissions.InsightsMlView)]
    [ProducesResponseType<ScoringRunView>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetScoringRun([FromRoute] Guid scoringRunId, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new GetScoringRunQuery(scoringRunId), cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpGet(InsightsRoutes.ScoringStatus)]
    [RequiresPermission(Permissions.InsightsView)]
    [ProducesResponseType<ScoringStatusView>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ScoringStatus(CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new GetScoringStatusQuery(), cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpGet(InsightsRoutes.Models)]
    [RequiresPermission(Permissions.InsightsMlView)]
    [ProducesResponseType<IReadOnlyList<ScoringModelView>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Models(CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new ListScoringModelsQuery(), cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpGet(InsightsRoutes.ModelEvaluation)]
    [RequiresPermission(Permissions.InsightsMlView)]
    [ProducesResponseType<ModelEvaluationView>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> ModelEvaluation([FromRoute] string version, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new GetModelEvaluationQuery(version), cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpGet(InsightsRoutes.ClvRefitReadiness)]
    [RequiresPermission(Permissions.InsightsMlView)]
    [EndpointDescription(
        "Whether the organization can start a per-organization CLV refit now: the ML switch, the customer and repeat customer "
        + "counts against the configured thresholds, the active refit run and the latest run.")]
    [ProducesResponseType<ClvRefitReadinessView>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ClvRefitReadiness(CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new GetClvRefitReadinessQuery(), cancellationToken);
        return FromResult(result, Ok);
    }

    [HttpPost(InsightsRoutes.ClvRefitRuns)]
    [RequiresPermission(Permissions.InsightsMlManage)]
    [EndpointDescription(
        "Queues a CLV refit on the organization's own anonymized order summaries. The fit runs in the background; poll the run "
        + "at the Location header.")]
    [ProducesResponseType<ClvRefitRunView>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> StartClvRefit(CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new StartClvRefitCommand(), cancellationToken);
        return FromResult(result, view => Accepted(ClvRefitRunLocation(view.Id), view));
    }

    [HttpGet(InsightsRoutes.ClvRefitRun)]
    [RequiresPermission(Permissions.InsightsMlView)]
    [ProducesResponseType<ClvRefitRunView>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetClvRefitRun([FromRoute] Guid runId, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new GetClvRefitRunQuery(runId), cancellationToken);
        return FromResult(result, Ok);
    }

    private static string ClvRefitRunLocation(Guid runId) => $"{InsightsRoutes.ClvRefitRuns}/{runId:D}";

    [HttpGet(InsightsRoutes.ContactScores)]
    [RequiresPermission(Permissions.InsightsView)]
    [EndpointDescription(
        "The segments of a contact, and its score entries. The score values and payloads are returned only to a caller "
        + "with the ML view; any other caller gets the segment chips and the model provenance.")]
    [ProducesResponseType<ContactScoresView>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ContactScores([FromRoute] Guid contactId, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new GetContactScoresQuery(contactId), cancellationToken);
        return FromResult(result, Ok);
    }
}
