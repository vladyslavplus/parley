namespace Parley.Api.Controllers.Crm.Requests;

/// <summary>Body of an order record. The currency is the organization currency and is not sent.</summary>
public sealed record RecordOrderRequest(
    Guid? ContactId,
    DateTimeOffset? OrderedAt,
    decimal? TotalAmount,
    int? LineCount,
    string? ExternalRef);
