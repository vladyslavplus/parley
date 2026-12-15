namespace Parley.Crm.Domain.Imports;

/// <summary>Field delimiters a CSV import accepts.</summary>
public static class CrmImportDelimiters
{
    public const string Comma = ",";

    public const string Semicolon = ";";

    public const string Tab = "\t";

    public static IReadOnlyList<string> All { get; } = [Comma, Semicolon, Tab];

    public static bool IsValid(string? delimiter) => delimiter is not null && All.Contains(delimiter);
}
