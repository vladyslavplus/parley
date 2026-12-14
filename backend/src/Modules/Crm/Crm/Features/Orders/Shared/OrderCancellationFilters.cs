namespace Parley.Crm.Features.Orders.Shared;

/// <summary>How the order list and summary treat cancellation rows. The default includes them.</summary>
public static class OrderCancellationFilters
{
    /// <summary>Cancellation rows are listed next to the orders. Default.</summary>
    public const string Include = "include";

    /// <summary>Cancellation rows are left out.</summary>
    public const string Exclude = "exclude";

    /// <summary>Only cancellation rows are listed.</summary>
    public const string Only = "only";

    public static bool IsValid(string? value) =>
        value is null or Include or Exclude or Only;
}
