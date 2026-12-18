using System.Runtime.CompilerServices;
using Parley.Campaigns.Domain.Campaigns;
using Parley.Campaigns.Persistence;

namespace Parley.Campaigns.Features.Campaigns.Schedule;

/// <summary>
/// The scheduled delivery sweep's statement. It is platform-wide, so it carries no organization predicate and reads the
/// table directly; it selects only the organization and campaign identifiers of ready campaigns whose planned send is due.
/// The partial index on the scheduled instant serves this query.
/// </summary>
public static class CampaignScheduleSweepSql
{
    private const string Campaigns = "\"" + CampaignsSchemaNames.Schema + "\".\"" + CampaignsSchemaNames.CampaignsTable + "\"";

    private const string DueStatement = $$"""
        SELECT c."organization_id" AS "organization_id", c."id" AS "campaign_id"
        FROM {{Campaigns}} c
        WHERE c."status" = {0}
          AND c."scheduled_at" IS NOT NULL
          AND c."scheduled_at" <= {1}
        """;

    /// <param name="now">The sweep time. A planned send at or before it is due.</param>
    public static FormattableString Due(DateTimeOffset now) =>
        FormattableStringFactory.Create(DueStatement, CampaignStatuses.Ready, now);
}
