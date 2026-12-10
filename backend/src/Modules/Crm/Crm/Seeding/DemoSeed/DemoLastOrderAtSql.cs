using Parley.Crm.Persistence;

namespace Parley.Crm.Seeding.DemoSeed;

/// <summary>
/// Refreshes the cached last order date of seeded customers. The demo import and the simulated order writer share it, so the
/// rule lives in one place.
/// </summary>
internal static class DemoLastOrderAtSql
{
    private static readonly string Contacts = Table(CrmSchemaNames.ContactsTable);

    private static readonly string Orders = Table(CrmSchemaNames.OrdersTable);

    /// <summary>
    /// Sets the latest non-cancellation order on the customers of one organization, counting only the orders that match
    /// <paramref name="orderFilter"/>. Only changed rows are written. The statement expects the @org parameter.
    /// </summary>
    public static string Refresh(string orderFilter) => $"""
        UPDATE {Contacts} c
        SET last_order_at = x.last_order_at
        FROM (
            SELECT o.contact_id, MAX(o.ordered_at) AS last_order_at
            FROM {Orders} o
            WHERE o.organization_id = @org AND NOT o.is_cancellation AND {orderFilter}
            GROUP BY o.contact_id) x
        WHERE c.organization_id = @org AND c.id = x.contact_id AND c.last_order_at IS DISTINCT FROM x.last_order_at
        """;

    private static string Table(string name) => "\"" + CrmSchemaNames.Schema + "\".\"" + name + "\"";
}
