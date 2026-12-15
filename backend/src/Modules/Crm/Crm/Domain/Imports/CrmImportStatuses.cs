namespace Parley.Crm.Domain.Imports;

/// <summary>Lifecycle states of a CSV import.</summary>
public static class CrmImportStatuses
{
    public const string Queued = "queued";

    public const string Running = "running";

    public const string Completed = "completed";

    public const string Failed = "failed";

    public static IReadOnlyList<string> All { get; } = [Queued, Running, Completed, Failed];
}
