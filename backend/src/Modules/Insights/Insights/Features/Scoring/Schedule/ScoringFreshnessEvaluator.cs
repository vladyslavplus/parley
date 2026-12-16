using Parley.Insights.Domain.Calendar;
using Parley.Insights.Domain.Ml;

namespace Parley.Insights.Features.Scoring.Schedule;

/// <summary>
/// Pure rules of score freshness and scheduled scoring. One evaluator serves the status endpoint and the recurring sweep,
/// so the badge an administrator sees and the run the sweep queues always agree.
/// </summary>
public static class ScoringFreshnessEvaluator
{
    public static ScoringFreshnessDecision Evaluate(ScoringFreshnessInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Schedule);

        var nowUtc = input.Now.UtcDateTime;
        var ordersChangedSinceLastRun = input.OrdersChangedAt is not null
            && (input.LastCompletedRun is null || input.OrdersChangedAt > input.LastCompletedRun.StartedAt);

        var freshness = Classify(input, nowUtc);
        return new ScoringFreshnessDecision(freshness, ordersChangedSinceLastRun, IsDue(input, nowUtc));
    }

    private static string Classify(ScoringFreshnessInput input, DateTime nowUtc)
    {
        if (!input.MlEnabled)
        {
            return ScoringFreshnessStatuses.MlDisabled;
        }

        if (input.EffectiveModelVersion is null)
        {
            return ScoringFreshnessStatuses.NoModel;
        }

        if (input.ActiveRunId is not null)
        {
            return ScoringFreshnessStatuses.Running;
        }

        if (input.LastCompletedRun is not { } lastCompleted)
        {
            return ScoringFreshnessStatuses.NeverScored;
        }

        if (lastCompleted.ModelVersion != input.EffectiveModelVersion)
        {
            return ScoringFreshnessStatuses.StaleModelChanged;
        }

        if (input.OrdersChangedAt is { } ordersChanged && ordersChanged > lastCompleted.StartedAt)
        {
            return ScoringFreshnessStatuses.StaleOrdersChanged;
        }

        if (lastCompleted.FinishedAt is { } finished && (nowUtc - finished) >= input.Schedule.StaleAfter)
        {
            return ScoringFreshnessStatuses.StaleAge;
        }

        return ScoringFreshnessStatuses.Fresh;
    }

    private static bool IsDue(ScoringFreshnessInput input, DateTime nowUtc)
    {
        var schedule = input.Schedule;
        if (!schedule.Enabled
            || !input.MlEnabled
            || input.EffectiveModelVersion is null
            || input.ActiveRunId is not null)
        {
            return false;
        }

        // Cooldown: neither a completed nor a failed run may be followed too soon by a scheduled one.
        DateTime? lastFinished = input.LastCompletedRun?.FinishedAt;
        if (input.LastFailedFinishedAt is { } failedFinished
            && (lastFinished is null || failedFinished > lastFinished))
        {
            lastFinished = failedFinished;
        }

        if (lastFinished is { } finishedAt && (nowUtc - finishedAt) < schedule.MinimumInterval)
        {
            return false;
        }

        if (input.LastCompletedRun is not { } lastCompleted)
        {
            return true;
        }

        if (lastCompleted.ModelVersion != input.EffectiveModelVersion)
        {
            return true;
        }

        if (input.OrdersChangedAt is { } ordersChanged
            && ordersChanged > lastCompleted.StartedAt
            && (nowUtc - ordersChanged) >= schedule.ChangeDebounce)
        {
            return true;
        }

        if (lastCompleted.FinishedAt is not { } lastCompletedAt)
        {
            return false;
        }

        var localHour = LocalHour(input.Now, input.TimeZoneId);
        if (localHour < schedule.DailyRunLocalHour)
        {
            return false;
        }

        var finishedInstant = new DateTimeOffset(DateTime.SpecifyKind(lastCompletedAt, DateTimeKind.Utc));
        var finishedLocalDate = LocalDate(finishedInstant, input.TimeZoneId);
        var todayLocalDate = LocalDate(input.Now, input.TimeZoneId);
        return finishedLocalDate < todayLocalDate;
    }

    private static int LocalHour(DateTimeOffset instant, string timeZoneId)
    {
        if (!OrganizationCalendar.IsKnownZone(timeZoneId))
        {
            return instant.UtcDateTime.Hour;
        }

        var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        return TimeZoneInfo.ConvertTime(instant, zone).Hour;
    }

    private static DateOnly LocalDate(DateTimeOffset instant, string timeZoneId) =>
        OrganizationCalendar.IsKnownZone(timeZoneId)
            ? OrganizationCalendar.LocalDate(instant, timeZoneId)
            : DateOnly.FromDateTime(instant.UtcDateTime);
}
