namespace Parley.Crm.Domain.SavedViews;

/// <summary>Table keys a saved view can target, each naming one CRM list.</summary>
public static class SavedViewTableKeys
{
    public const string Contacts = "contacts";

    public const string Companies = "companies";

    public const string Deals = "deals";

    public const string Tasks = "tasks";

    public const string Orders = "orders";

    /// <summary>Every supported table key, in declaration order.</summary>
    public static IReadOnlyList<string> All { get; } = [Contacts, Companies, Deals, Tasks, Orders];

    public static bool IsKnown(string? value) => value is Contacts or Companies or Deals or Tasks or Orders;
}
