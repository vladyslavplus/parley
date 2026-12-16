namespace Parley.Crm.Contracts.Audit;

/// <summary>
/// Entity type names stored with CRM audit rows.
/// </summary>
public static class CrmAuditTargetTypes
{
    public const string Contact = "contact";

    public const string Company = "company";

    public const string ContactExport = "contact_export";

    public const string CrmImport = "crm_import";

    public const string Deal = "deal";

    public const string Task = "task";

    public const string Note = "note";

    public const string OrderWebhook = "order_webhook";
}
