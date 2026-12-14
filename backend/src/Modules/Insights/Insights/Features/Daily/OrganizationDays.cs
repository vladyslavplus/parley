using Parley.Identity.Contracts.Organizations;
using Parley.Insights.Domain.Calendar;

namespace Parley.Insights.Features.Daily;

/// <summary>The organization calendar day that the daily run and the on-demand refreshes compute.</summary>
public static class OrganizationDays
{
    /// <summary>The organization's calendar day at the instant, in its own time zone. A zone the host does not know falls back to UTC.</summary>
    public static async Task<DateOnly> TodayAsync(
        IOrganizationDirectory organizations,
        TimeProvider timeProvider,
        Guid organizationId,
        CancellationToken cancellationToken)
    {
        var instant = timeProvider.GetUtcNow();
        var organization = (await organizations.ListAsync(cancellationToken))
            .FirstOrDefault(row => row.OrganizationId == organizationId);
        return organization is null || !OrganizationCalendar.IsKnownZone(organization.TimeZone)
            ? DateOnly.FromDateTime(instant.UtcDateTime)
            : OrganizationCalendar.LocalDate(instant, organization.TimeZone);
    }
}
