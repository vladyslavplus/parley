using System.Text.Json;
using Parley.Crm.Domain.Activities;

namespace Parley.Crm.Features.Orders.Shared;

/// <summary>The safe payload of an <c>order_recorded</c> timeline entry, with the field names the demo seed writes.</summary>
public static class OrderActivityPayload
{
    public static string For(string invoiceNumber, decimal totalAmount, string currency, bool isCancellation) =>
        JsonSerializer.Serialize(new Dictionary<string, object>(StringComparer.Ordinal)
        {
            [ActivityPayloadKeys.InvoiceNo] = invoiceNumber,
            [ActivityPayloadKeys.TotalAmount] = totalAmount,
            [ActivityPayloadKeys.Currency] = currency,
            [ActivityPayloadKeys.IsCancellation] = isCancellation,
        });
}
