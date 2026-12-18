namespace Parley.Campaigns.Domain.Webhooks;

/// <summary>Delivery event types accepted by the signed inbound webhook.</summary>
public static class DeliveryWebhookEventTypes
{
    public const string HardBounce = "hard_bounce";

    public const string Complaint = "complaint";

    public static IReadOnlyList<string> All { get; } = [HardBounce, Complaint];

    public static bool IsKnown(string? value) =>
        value is not null && All.Contains(value, StringComparer.Ordinal);
}
