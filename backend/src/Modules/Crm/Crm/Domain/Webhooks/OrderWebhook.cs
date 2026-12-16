using Parley.SharedKernel.Persistence.Entities;

namespace Parley.Crm.Domain.Webhooks;

/// <summary>
/// The signed inbound order webhook of an organization. One row per organization; the signing secret is shown once when it
/// is issued or rotated and is stored only for signature checks.
/// </summary>
public sealed class OrderWebhook : BusinessEntity
{
    public bool Enabled { get; set; }

    /// <summary>The signing secret, prefixed with <c>whsec_</c>. Never returned by the read endpoints.</summary>
    public string SigningSecret { get; set; } = string.Empty;

    /// <summary>The first characters of <see cref="SigningSecret"/>, shown so an administrator can tell secrets apart.</summary>
    public string SecretPrefix { get; set; } = string.Empty;

    /// <summary>Instant the current secret was issued or rotated, UTC.</summary>
    public DateTime SecretRotatedAt { get; set; }

    /// <summary>Instant of the latest received request, including duplicates, UTC; null before the first request.</summary>
    public DateTime? LastReceivedAt { get; set; }

    public Guid UpdatedByUserId { get; set; }
}
