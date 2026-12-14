namespace Parley.Crm.Domain.Activities;

/// <summary>
/// Field names of the activity payloads. The demo seed and the live handlers (deal moves, deal closures, orders) write the
/// same names, so the timeline renders seeded and live entries the same way.
/// </summary>
public static class ActivityPayloadKeys
{
    public const string InvoiceNo = "invoiceNo";
    public const string TotalAmount = "totalAmount";
    public const string Currency = "currency";
    public const string IsCancellation = "isCancellation";
    public const string FromStageId = "fromStageId";
    public const string FromStageName = "fromStageName";
    public const string ToStageId = "toStageId";
    public const string ToStageName = "toStageName";
    public const string StageName = "stageName";
    public const string Status = "status";
}
