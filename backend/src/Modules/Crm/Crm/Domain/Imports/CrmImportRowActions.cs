namespace Parley.Crm.Domain.Imports;

/// <summary>What a preview reports will happen to one CSV row.</summary>
public static class CrmImportRowActions
{
    public const string Create = "create";

    public const string Update = "update";

    public const string Skip = "skip";

    public const string Error = "error";

    public static IReadOnlyList<string> All { get; } = [Create, Update, Skip, Error];
}
