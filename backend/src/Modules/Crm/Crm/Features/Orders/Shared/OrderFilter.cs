namespace Parley.Crm.Features.Orders.Shared;

/// <summary>
/// The filters the order list and the order summary share. Every filter is optional; a null filter matches every order the
/// caller may see.
/// </summary>
/// <param name="Search">Case-insensitive text the invoice number must contain.</param>
/// <param name="ContactId">Only orders of this contact.</param>
/// <param name="CompanyId">Only orders of contacts of this company.</param>
/// <param name="OrderedFrom">Earliest order instant, inclusive.</param>
/// <param name="OrderedTo">Order instant the range ends before, exclusive.</param>
/// <param name="Source">Only orders of this source, one of <c>OrderSources</c>.</param>
/// <param name="Cancellations">One of <see cref="OrderCancellationFilters"/>; null means include.</param>
public sealed record OrderFilter(
    string? Search,
    Guid? ContactId,
    Guid? CompanyId,
    DateTimeOffset? OrderedFrom,
    DateTimeOffset? OrderedTo,
    string? Source,
    string? Cancellations);
