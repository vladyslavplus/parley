namespace Parley.Crm.Contracts.Audit;

/// <summary>
/// Action codes of CRM audit events. Rows carry the code and the record identifier,
/// never personal payloads.
/// </summary>
public static class CrmAuditActions
{
    public const string ContactDeleted = "crm.contact.deleted";

    public const string ContactRestored = "crm.contact.restored";

    public const string CompanyDeleted = "crm.company.deleted";

    public const string CompanyRestored = "crm.company.restored";

    public const string ContactsExported = "crm.contacts.exported";

    public const string ContactsImported = "crm.contacts.imported";

    public const string OrdersImported = "crm.orders.imported";

    public const string DealDeleted = "crm.deal.deleted";

    public const string DealRestored = "crm.deal.restored";

    public const string TaskDeleted = "crm.task.deleted";

    public const string NoteDeleted = "crm.note.deleted";

    public const string OrderWebhookSecretRotated = "crm.order_webhook.secret_rotated";

    public const string OrderWebhookUpdated = "crm.order_webhook.updated";

    public const string OrderWebhookDeleted = "crm.order_webhook.deleted";
}
