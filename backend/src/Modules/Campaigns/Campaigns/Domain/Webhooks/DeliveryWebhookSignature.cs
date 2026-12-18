using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Parley.Campaigns.Domain.Webhooks;

/// <summary>
/// Computation and constant-time verification of the delivery webhook signature. The signed text is the timestamp header, a
/// dot and the exact raw request body, keyed with the organization's signing secret.
/// </summary>
public static class DeliveryWebhookSignature
{
    /// <summary>Signature header value for a timestamp header and raw body.</summary>
    public static string Compute(string secret, string timestampHeader, ReadOnlySpan<byte> rawBody)
    {
        var signed = Encoding.UTF8.GetBytes(timestampHeader + ".");
        var payload = new byte[signed.Length + rawBody.Length];
        signed.CopyTo(payload, 0);
        rawBody.CopyTo(payload.AsSpan(signed.Length));

        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), payload);
        return DeliveryWebhookHeaders.SignaturePrefix + Convert.ToHexStringLower(hash);
    }

    /// <summary>True when the presented signature is well formed and equals the expected signature. Never throws for a malformed value.</summary>
    public static bool Matches(string secret, string timestampHeader, ReadOnlySpan<byte> rawBody, string? presentedSignature)
    {
        if (string.IsNullOrEmpty(secret)
            || string.IsNullOrEmpty(timestampHeader)
            || presentedSignature is null
            || !presentedSignature.StartsWith(DeliveryWebhookHeaders.SignaturePrefix, StringComparison.Ordinal))
        {
            return false;
        }

        var hex = presentedSignature.AsSpan(DeliveryWebhookHeaders.SignaturePrefix.Length);
        if (hex.Length != HMACSHA256.HashSizeInBytes * 2)
        {
            return false;
        }

        byte[] presented;
        try
        {
            presented = Convert.FromHexString(hex);
        }
        catch (FormatException)
        {
            return false;
        }

        if (presented.Length != HMACSHA256.HashSizeInBytes)
        {
            return false;
        }

        var signed = Encoding.UTF8.GetBytes(timestampHeader + ".");
        var payload = new byte[signed.Length + rawBody.Length];
        signed.CopyTo(payload, 0);
        rawBody.CopyTo(payload.AsSpan(signed.Length));
        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), payload);
        return CryptographicOperations.FixedTimeEquals(expected, presented);
    }

    /// <summary>
    /// Parses the Unix UTC seconds of the timestamp header and checks that it lies within the replay window around
    /// <paramref name="now"/>. The boundary is inclusive.
    /// </summary>
    public static bool TryParseTimestamp(string? header, DateTimeOffset now, TimeSpan replayWindow, out DateTimeOffset timestamp)
    {
        timestamp = default;
        if (string.IsNullOrWhiteSpace(header)
            || !long.TryParse(header, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
        {
            return false;
        }

        DateTimeOffset parsed;
        try
        {
            parsed = DateTimeOffset.FromUnixTimeSeconds(seconds);
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }

        if (Math.Abs((now - parsed).TotalSeconds) > replayWindow.TotalSeconds)
        {
            return false;
        }

        timestamp = parsed;
        return true;
    }
}
