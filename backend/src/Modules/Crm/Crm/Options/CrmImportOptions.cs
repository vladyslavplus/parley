namespace Parley.Crm.Options;

/// <summary>
/// CSV import settings. Bind to the <c>CrmImports</c> section.
/// </summary>
public sealed class CrmImportOptions
{
    public const string SectionName = "CrmImports";

    private const string DefaultDirectory = "crm-imports";

    private const string DefaultQueueName = "default";

    /// <summary>Local directory the source and error files are written to. Relative paths resolve from the process working directory.</summary>
    public string Directory { get; set; } = DefaultDirectory;

    /// <summary>Hangfire queue import jobs are enqueued on. Must be a queue a server listens on.</summary>
    public string QueueName { get; set; } = DefaultQueueName;

    /// <summary>Largest accepted raw UTF-8 CSV size in bytes.</summary>
    public int MaxCsvBytes { get; set; } = 2_097_152;

    /// <summary>Largest accepted number of data rows.</summary>
    public int MaxRows { get; set; } = 10_000;

    /// <summary>Rows sampled by a preview response.</summary>
    public int PreviewSampleRows { get; set; } = 25;

    /// <summary>Row errors included in a preview response.</summary>
    public int PreviewMaxErrors { get; set; } = 50;

    /// <summary>Rows processed per background job batch.</summary>
    public int BatchSize { get; set; } = 200;

    /// <summary>How long an import, its source file and its error report stay available.</summary>
    public TimeSpan FileLifetime { get; set; } = TimeSpan.FromHours(24);
}
