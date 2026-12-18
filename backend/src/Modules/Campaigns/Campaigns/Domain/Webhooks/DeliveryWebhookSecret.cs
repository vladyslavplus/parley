using System.Security.Cryptography;

namespace Parley.Campaigns.Domain.Webhooks;

/// <summary>Generation and display prefix of delivery webhook signing secrets.</summary>
public static class DeliveryWebhookSecret
{
    private const int SecretRandomBytes = 32;

    private const int PrefixLength = 12;

    /// <summary>Generates a new secret: <c>whsec_</c> followed by 64 lowercase hex characters.</summary>
    public static string Generate() =>
        DeliveryWebhookHeaders.SecretPrefixTag + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(SecretRandomBytes));

    /// <summary>The first <see cref="PrefixLength"/> characters of a secret, shown instead of the full value.</summary>
    public static string PrefixOf(string secret) => secret[..PrefixLength];
}
