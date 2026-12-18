namespace Parley.Campaigns.Features.Campaigns.Schedule;

/// <summary>Unmapped row of the schedule sweep: a ready campaign whose planned send is due, with its organization.</summary>
public sealed class CampaignScheduleCandidate
{
    public Guid OrganizationId { get; set; }

    public Guid CampaignId { get; set; }
}
