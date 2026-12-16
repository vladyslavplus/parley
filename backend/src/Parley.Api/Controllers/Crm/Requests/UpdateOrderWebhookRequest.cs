namespace Parley.Api.Controllers.Crm.Requests;

/// <summary>Body of the order webhook update: whether the receiver accepts signed orders.</summary>
public sealed record UpdateOrderWebhookRequest(bool Enabled);
