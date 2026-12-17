using Parley.Insights.Domain.Ml;

namespace Parley.Insights.Features.Clv.Refit.Shared;

/// <summary>
/// One per-organization CLV refit run as the API shows it. <c>ModelVersion</c> is the registered organization-owned model the
/// completed run produced; <c>CustomersUsed</c> and <c>RepeatCustomersUsed</c> come from the fit diagnostics.
/// </summary>
public sealed record ClvRefitRunView(
    Guid Id,
    string Status,
    string? ModelVersion,
    int CustomersUsed,
    int RepeatCustomersUsed,
    string? ErrorCode,
    DateTime CreatedAt,
    DateTime? StartedAt,
    DateTime? CompletedAt)
{
    public static ClvRefitRunView From(ClvRefitRun run) => new(
        run.Id,
        run.Status,
        run.ModelVersion,
        run.CustomersUsed,
        run.RepeatCustomersUsed,
        run.ErrorCode,
        run.CreatedAt,
        run.StartedAt,
        run.CompletedAt);
}
