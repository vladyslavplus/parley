namespace Parley.Crm.Features.Webhooks.Receive;

/// <summary>Body of an inbound order webhook request. Every field is nullable so missing values are validated uniformly.</summary>
public sealed record OrderWebhookPayload
{
    public string? ExternalRef { get; init; }

    public string? OrderedAt { get; init; }

    public decimal? TotalAmount { get; init; }

    public int? LineCount { get; init; }

    public bool? IsCancellation { get; init; }

    public string? ContactExternalRef { get; init; }

    public string? ContactEmail { get; init; }
}
