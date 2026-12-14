namespace Parley.Crm.Domain.Imports;

/// <summary>Record kinds a CSV import can load. A new value is a code change.</summary>
public static class CrmImportKinds
{
    public const string Contacts = "contacts";

    public const string Orders = "orders";

    public static IReadOnlyList<string> All { get; } = [Contacts, Orders];
}
