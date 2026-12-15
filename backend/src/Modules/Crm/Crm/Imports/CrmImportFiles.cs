using System.Text.RegularExpressions;

namespace Parley.Crm.Imports;

/// <summary>
/// Names of the import files. Every name is derived from the import identifier, so a request can
/// never choose a path, and <see cref="IsValidFileName"/> guards every read from storage.
/// </summary>
public static partial class CrmImportFiles
{
    private const string Extension = ".csv";

    private const string SourceSuffix = "-source";

    private const string ErrorSuffix = "-errors";

    /// <summary>File name the browser receives on error report download.</summary>
    public const string ErrorDownloadName = "import-errors.csv";

    public static string SourceFileNameFor(Guid importId) => $"{importId:N}{SourceSuffix}{Extension}";

    public static string ErrorFileNameFor(Guid importId) => $"{importId:N}{ErrorSuffix}{Extension}";

    public static bool IsValidFileName(string? fileName) => fileName is not null && FileNamePattern().IsMatch(fileName);

    [GeneratedRegex(@"^[0-9a-f]{32}-(source|errors)\.csv$", RegexOptions.CultureInvariant)]
    private static partial Regex FileNamePattern();
}
