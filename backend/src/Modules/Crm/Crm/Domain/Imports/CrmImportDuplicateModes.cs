namespace Parley.Crm.Domain.Imports;

/// <summary>What a contact import does when a row matches an existing live contact.</summary>
public static class CrmImportDuplicateModes
{
    public const string Skip = "skip";

    public const string Update = "update";

    public static IReadOnlyList<string> All { get; } = [Skip, Update];
}
