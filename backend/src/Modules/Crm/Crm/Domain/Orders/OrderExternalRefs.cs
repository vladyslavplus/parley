namespace Parley.Crm.Domain.Orders;

/// <summary>
/// External references of the orders a user records or cancels. The reference is unique per organization and source, so a
/// generated one derives from the identifier, which is unique by construction.
/// </summary>
public static class OrderExternalRefs
{
    /// <summary>Prefix of the reference of a manually recorded order that did not name one.</summary>
    public const string ManualPrefix = "manual-";

    /// <summary>Prefix of the reference of a cancellation row, followed by the identifier of the cancelled order.</summary>
    public const string CancellationPrefix = "cancel-";

    /// <summary>Reference of a manual order without a given one.</summary>
    public static string ForManual(Guid orderId) => ManualPrefix + orderId.ToString("N");

    /// <summary>Reference of the cancellation row of an order. One cancellation exists per order, so it is unique.</summary>
    public static string ForCancellation(Guid cancelledOrderId) => CancellationPrefix + cancelledOrderId.ToString("N");
}
