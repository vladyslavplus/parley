namespace Parley.Campaigns.Shared;

/// <summary>
/// Input, column and template sandbox limits of the campaigns module. Validators, column mappings and the
/// template renderer read the same values.
/// </summary>
public static class CampaignsLimits
{
    public const int NameMaximumLength = 200;

    public const int LocaleMaximumLength = 10;

    public const int SubjectMaximumLength = 300;

    /// <summary>Longest template body, in characters, before parsing.</summary>
    public const int TemplateBodyMaximumLength = 100_000;

    /// <summary>Deepest nesting of template scopes (blocks inside blocks).</summary>
    public const int TemplateMaximumRecursion = 20;

    /// <summary>Most statements one render executes.</summary>
    public const int TemplateMaximumSteps = 10_000;

    /// <summary>Most characters one render writes.</summary>
    public const int TemplateMaximumOutputSize = 1_000_000;

    public const int SegmentNameMaximumLength = 200;

    /// <summary>Most owners, countries, tags or RFM segments one segment definition lists.</summary>
    public const int SegmentListMaximumCount = 50;

    public const int SegmentCountryCodeLength = 2;

    public const int SegmentRfmSegmentMaximumLength = 32;

    /// <summary>Largest recency filter, in days.</summary>
    public const int SegmentDaysSinceLastOrderMaximum = 3650;

    /// <summary>Deepest child group nesting allowed under the root group.</summary>
    public const int SegmentMaxDepth = 3;

    /// <summary>Most child groups one rule group lists.</summary>
    public const int SegmentMaxGroupsPerLevel = 10;

    /// <summary>Most groups in one segment definition tree, including the root.</summary>
    public const int SegmentMaxTotalNodes = 25;

    /// <summary>Most custom field filters one group lists.</summary>
    public const int SegmentCustomFieldMaximumCount = 20;

    /// <summary>Longest custom field filter value accepted.</summary>
    public const int SegmentCustomFieldValueMaximumLength = 200;

    /// <summary>Contact identifiers returned as the sample of a segment preview.</summary>
    public const int SegmentPreviewSampleSize = 20;

    /// <summary>Most contacts one add or remove members request accepts.</summary>
    public const int SegmentMembersBulkMaximumCount = 200;

    /// <summary>Most manually added contacts one segment holds.</summary>
    public const int SegmentMembersMaximumCount = 10_000;

    /// <summary>
    /// Most recipient rows one recipients-list request scans, whatever the filters match. A filter that matches few rows
    /// returns the items found so far with a cursor at the scan position, so the client asks for the next part.
    /// </summary>
    public const int RecipientScanCap = 1000;

    public const int StatusMaximumLength = 32;

    public const int HoldoutSeedMaximumLength = 64;

    public const int EmailMaximumLength = 320;

    /// <summary>Longest deterministic message id: two guids, a separator, and a domain of at most 253 characters.</summary>
    public const int MessageIdMaximumLength = 400;

    /// <summary>Longest stored error code.</summary>
    public const int ErrorCodeMaximumLength = 100;

    /// <summary>Longest stored scoring model version, as the registry allows it.</summary>
    public const int TargetingModelVersionMaximumLength = 64;

    /// <summary>Longest stored model provenance, as the registry allows it.</summary>
    public const int TargetingProvenanceMaximumLength = 32;

    /// <summary>Largest raw body of an inbound delivery webhook request.</summary>
    public const int DeliveryWebhookMaximumBodyBytes = 64 * 1024;

    /// <summary>Column length of a delivery webhook signing secret.</summary>
    public const int DeliveryWebhookSecretMaximumLength = 128;

    /// <summary>Column length of the displayed prefix of a delivery webhook signing secret.</summary>
    public const int DeliveryWebhookSecretPrefixMaximumLength = 16;

    /// <summary>Longest external event identifier accepted by the delivery webhook.</summary>
    public const int DeliveryWebhookEventIdMaximumLength = 200;

    /// <summary>Longest stored delivery webhook event type.</summary>
    public const int DeliveryWebhookEventTypeMaximumLength = 32;
}
