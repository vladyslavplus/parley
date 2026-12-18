namespace Parley.Campaigns.Domain.Webhooks;

/// <summary>Header names and signature prefixes of the signed inbound email-events webhook.</summary>
public static class DeliveryWebhookHeaders
{
    /// <summary>Unix UTC seconds at which the sender signed the request.</summary>
    public const string TimestampHeader = "X-Parley-Timestamp";

    /// <summary>Lowercase hex HMAC-SHA256 of the timestamp and the raw body, prefixed with <see cref="SignaturePrefix"/>.</summary>
    public const string SignatureHeader = "X-Parley-Signature";

    /// <summary>Prefix of the signature header value.</summary>
    public const string SignaturePrefix = "v1=";

    /// <summary>Prefix of every generated signing secret.</summary>
    public const string SecretPrefixTag = "whsec_";
}
