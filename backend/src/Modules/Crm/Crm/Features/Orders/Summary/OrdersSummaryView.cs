namespace Parley.Crm.Features.Orders.Summary;

/// <summary>Totals of the filtered orders. Amounts are net in <paramref name="Currency"/>.</summary>
/// <param name="Orders">Orders that are not cancellation rows.</param>
/// <param name="Cancellations">Cancellation rows.</param>
/// <param name="NetRevenue">Sum of all totals; cancellations are negative.</param>
/// <param name="Customers">Distinct contacts with an order in the filter.</param>
/// <param name="Currency">Organization currency, ISO 4217.</param>
public sealed record OrdersSummaryView(
    int Orders,
    int Cancellations,
    decimal NetRevenue,
    int Customers,
    string Currency);
