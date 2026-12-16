using AwesomeAssertions;
using Parley.Insights.Domain.Ml;
using Parley.Insights.Features.Scoring.Schedule;
using Parley.Insights.Options;
using Xunit;

namespace Parley.UnitTests.Insights.Scoring;

public sealed class ScoringFreshnessEvaluatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Evaluate_ClassifiesMlDisabledBeforeAnythingElse()
    {
        var decision = ScoringFreshnessEvaluator.Evaluate(CreateInput(mlEnabled: false));

        decision.Freshness.Should().Be(ScoringFreshnessStatuses.MlDisabled);
    }

    [Fact]
    public void Evaluate_ClassifiesNoModel()
    {
        var decision = ScoringFreshnessEvaluator.Evaluate(CreateInput(effectiveVersion: null));

        decision.Freshness.Should().Be(ScoringFreshnessStatuses.NoModel);
    }

    [Fact]
    public void Evaluate_ClassifiesRunning()
    {
        var decision = ScoringFreshnessEvaluator.Evaluate(CreateInput(activeRunId: Guid.NewGuid()));

        decision.Freshness.Should().Be(ScoringFreshnessStatuses.Running);
    }

    [Fact]
    public void Evaluate_ClassifiesNeverScored()
    {
        var decision = ScoringFreshnessEvaluator.Evaluate(CreateInput());

        decision.Freshness.Should().Be(ScoringFreshnessStatuses.NeverScored);
        decision.OrdersChangedSinceLastRun.Should().BeFalse();
    }

    [Fact]
    public void Evaluate_ClassifiesStaleModelChanged()
    {
        var decision = ScoringFreshnessEvaluator.Evaluate(CreateInput(
            effectiveVersion: "v2",
            lastCompleted: Completed("v1", Now.AddHours(-2).UtcDateTime, Now.AddHours(-1).UtcDateTime)));

        decision.Freshness.Should().Be(ScoringFreshnessStatuses.StaleModelChanged);
    }

    [Fact]
    public void Evaluate_ClassifiesStaleOrdersChanged()
    {
        var started = Now.AddHours(-2).UtcDateTime;
        var decision = ScoringFreshnessEvaluator.Evaluate(CreateInput(
            lastCompleted: Completed("v1", started, Now.AddHours(-1).UtcDateTime),
            ordersChangedAt: started.AddMinutes(1).ToUniversalTime()));

        decision.Freshness.Should().Be(ScoringFreshnessStatuses.StaleOrdersChanged);
        decision.OrdersChangedSinceLastRun.Should().BeTrue();
    }

    [Fact]
    public void Evaluate_ClassifiesStaleAgeAtTheInclusiveBoundary()
    {
        var schedule = Schedule();
        var decision = ScoringFreshnessEvaluator.Evaluate(CreateInput(
            lastCompleted: Completed("v1", Now.AddDays(-2).UtcDateTime, now: Now.AddHours(-36).UtcDateTime),
            schedule: schedule));

        decision.Freshness.Should().Be(ScoringFreshnessStatuses.StaleAge);
    }

    [Fact]
    public void Evaluate_ClassifiesFresh()
    {
        var decision = ScoringFreshnessEvaluator.Evaluate(CreateInput(
            lastCompleted: Completed("v1", Now.AddHours(-2).UtcDateTime, Now.AddHours(-1).UtcDateTime)));

        decision.Freshness.Should().Be(ScoringFreshnessStatuses.Fresh);
    }

    [Fact]
    public void Evaluate_OrdersChangedSinceLastRun_ComparesTheLatestChangeWithTheRunStart()
    {
        var started = Now.AddHours(-2).UtcDateTime;
        var lastCompleted = Completed("v1", started, Now.AddHours(-1).UtcDateTime);

        ScoringFreshnessEvaluator.Evaluate(CreateInput(lastCompleted: lastCompleted, ordersChangedAt: started.AddMinutes(1).ToUniversalTime()))
            .OrdersChangedSinceLastRun.Should().BeTrue();
        ScoringFreshnessEvaluator.Evaluate(CreateInput(lastCompleted: lastCompleted, ordersChangedAt: started.AddMinutes(-1).ToUniversalTime()))
            .OrdersChangedSinceLastRun.Should().BeFalse();
        ScoringFreshnessEvaluator.Evaluate(CreateInput(ordersChangedAt: Now.AddMinutes(-1).UtcDateTime))
            .OrdersChangedSinceLastRun.Should().BeTrue();
    }

    [Fact]
    public void Evaluate_HoldsOrdersDuringTheDebounce_ThenQueuesPastIt()
    {
        var schedule = Schedule(dailyRunLocalHour: 23, changeDebounce: TimeSpan.FromMinutes(15), minimumInterval: TimeSpan.Zero);
        var lastCompleted = Completed("v1", Now.AddHours(-2).UtcDateTime, Now.AddHours(-1).UtcDateTime);

        var held = ScoringFreshnessEvaluator.Evaluate(CreateInput(
            lastCompleted: lastCompleted,
            ordersChangedAt: Now.AddMinutes(-10).UtcDateTime,
            schedule: schedule));
        var due = ScoringFreshnessEvaluator.Evaluate(CreateInput(
            lastCompleted: lastCompleted,
            ordersChangedAt: Now.AddMinutes(-16).UtcDateTime,
            schedule: schedule));

        held.OrdersChangedSinceLastRun.Should().BeTrue();
        held.IsDueForScheduledRun.Should().BeFalse();
        due.IsDueForScheduledRun.Should().BeTrue();
    }

    [Fact]
    public void Evaluate_CooldownHoldsAfterACompletedRun_ThenReleasesAtTheMinimumInterval()
    {
        var schedule = Schedule(dailyRunLocalHour: 23, minimumInterval: TimeSpan.FromHours(1));
        var started = Now.AddHours(-4).UtcDateTime;
        var ordersChangedAt = Now.AddHours(-2).UtcDateTime;

        var held = ScoringFreshnessEvaluator.Evaluate(CreateInput(
            lastCompleted: Completed("v1", started, Now.AddMinutes(-30).UtcDateTime),
            ordersChangedAt: ordersChangedAt,
            schedule: schedule));
        var released = ScoringFreshnessEvaluator.Evaluate(CreateInput(
            lastCompleted: Completed("v1", started, Now.AddHours(-1).UtcDateTime),
            ordersChangedAt: ordersChangedAt,
            schedule: schedule));

        held.IsDueForScheduledRun.Should().BeFalse();
        released.IsDueForScheduledRun.Should().BeTrue();
    }

    [Fact]
    public void Evaluate_CooldownAlsoHoldsAfterAFailedRun()
    {
        var schedule = Schedule(dailyRunLocalHour: 23, minimumInterval: TimeSpan.FromHours(1));
        var lastCompleted = Completed("v1", Now.AddHours(-4).UtcDateTime, Now.AddHours(-3).UtcDateTime);
        var ordersChangedAt = Now.AddHours(-2).UtcDateTime;

        var held = ScoringFreshnessEvaluator.Evaluate(CreateInput(
            lastCompleted: lastCompleted,
            lastFailedFinishedAt: Now.AddMinutes(-30).UtcDateTime,
            ordersChangedAt: ordersChangedAt,
            schedule: schedule));
        var released = ScoringFreshnessEvaluator.Evaluate(CreateInput(
            lastCompleted: lastCompleted,
            lastFailedFinishedAt: Now.AddHours(-1).UtcDateTime,
            ordersChangedAt: ordersChangedAt,
            schedule: schedule));

        held.IsDueForScheduledRun.Should().BeFalse();
        released.IsDueForScheduledRun.Should().BeTrue();
    }

    [Fact]
    public void Evaluate_DailyRunUsesTheOrganizationTimeZoneAndLocalHour()
    {
        // 2026-01-15 00:59 UTC is 02:59 in Europe/Kyiv (UTC+2 in January); one minute later it is 03:00 local.
        var schedule = Schedule(dailyRunLocalHour: 3, minimumInterval: TimeSpan.FromHours(1));
        var finished = new DateTime(2026, 1, 14, 20, 0, 0, DateTimeKind.Utc);
        var lastCompleted = Completed("v1", finished.AddHours(-1), finished);
        var earlyNow = new DateTimeOffset(2026, 1, 15, 0, 59, 0, TimeSpan.Zero);
        var dueNow = new DateTimeOffset(2026, 1, 15, 1, 0, 0, TimeSpan.Zero);

        var early = ScoringFreshnessEvaluator.Evaluate(CreateInput(
            lastCompleted: lastCompleted,
            now: earlyNow,
            timeZoneId: "Europe/Kyiv",
            schedule: schedule));
        var due = ScoringFreshnessEvaluator.Evaluate(CreateInput(
            lastCompleted: lastCompleted,
            now: dueNow,
            timeZoneId: "Europe/Kyiv",
            schedule: schedule));

        early.IsDueForScheduledRun.Should().BeFalse("the local hour is 02:59");
        due.IsDueForScheduledRun.Should().BeTrue("the local hour reached 03:00 on a new local date");
    }

    [Fact]
    public void Evaluate_DailyRunDoesNotRepeatOnTheSameLocalDate()
    {
        var schedule = Schedule(dailyRunLocalHour: 3, minimumInterval: TimeSpan.Zero);
        var finished = new DateTime(2026, 1, 15, 0, 30, 0, DateTimeKind.Utc); // 02:30 in Europe/Kyiv
        var now = new DateTimeOffset(2026, 1, 15, 1, 5, 0, TimeSpan.Zero); // 03:05 in Europe/Kyiv

        var decision = ScoringFreshnessEvaluator.Evaluate(CreateInput(
            lastCompleted: Completed("v1", finished.AddHours(-1), finished),
            now: now,
            timeZoneId: "Europe/Kyiv",
            schedule: schedule));

        decision.IsDueForScheduledRun.Should().BeFalse();
    }

    [Fact]
    public void Evaluate_NeverScoredOrModelChangedIsDueAfterCooldown()
    {
        var schedule = Schedule(dailyRunLocalHour: 23, minimumInterval: TimeSpan.FromHours(1));

        ScoringFreshnessEvaluator.Evaluate(CreateInput(schedule: schedule)).IsDueForScheduledRun.Should().BeTrue();
        ScoringFreshnessEvaluator.Evaluate(CreateInput(
            effectiveVersion: "v2",
            lastCompleted: Completed("v1", Now.AddHours(-4).UtcDateTime, Now.AddHours(-3).UtcDateTime),
            schedule: schedule)).IsDueForScheduledRun.Should().BeTrue();
    }

    private static ScoringFreshnessInput CreateInput(
        bool mlEnabled = true,
        string? effectiveVersion = "v1",
        Guid? activeRunId = null,
        ScoringRunSnapshot? lastCompleted = null,
        DateTime? lastFailedFinishedAt = null,
        DateTime? ordersChangedAt = null,
        DateTimeOffset? now = null,
        string timeZoneId = "UTC",
        InsightsScoringScheduleOptions? schedule = null) => new(
        mlEnabled,
        effectiveVersion,
        activeRunId,
        lastCompleted,
        lastFailedFinishedAt,
        ordersChangedAt,
        now ?? Now,
        timeZoneId,
        schedule ?? Schedule());

    private static ScoringRunSnapshot Completed(string version, DateTime startedAt, DateTime? now = null) =>
        new(version, startedAt, now, 10);

    private static InsightsScoringScheduleOptions Schedule(
        bool enabled = true,
        int dailyRunLocalHour = 23,
        TimeSpan? changeDebounce = null,
        TimeSpan? minimumInterval = null,
        TimeSpan? staleAfter = null) => new()
        {
            Enabled = enabled,
            DailyRunLocalHour = dailyRunLocalHour,
            ChangeDebounce = changeDebounce ?? TimeSpan.FromMinutes(15),
            MinimumInterval = minimumInterval ?? TimeSpan.FromHours(1),
            StaleAfter = staleAfter ?? TimeSpan.FromHours(36),
        };
}
