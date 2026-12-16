namespace Parley.Api.RateLimiting;

/// <summary>Rate-limit policy names of the CRM endpoints that accept anonymous requests.</summary>
public static class CrmRateLimitPolicies
{
    /// <summary>Inbound signed order webhook requests, per client address.</summary>
    public const string OrderWebhook = "crm-order-webhook";
}
