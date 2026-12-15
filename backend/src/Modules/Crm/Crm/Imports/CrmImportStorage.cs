using Microsoft.Extensions.Options;
using Parley.Crm.Options;

namespace Parley.Crm.Imports;

/// <summary>
/// Local file storage of the import directory. Every path is the import directory plus a file
/// name that passed <see cref="CrmImportFiles.IsValidFileName"/>, and the resolved path must stay
/// inside the directory.
/// </summary>
public sealed class CrmImportStorage(IOptions<CrmImportOptions> options)
{
    public const string TemporaryExtension = ".tmp";

    private readonly string _root = Path.GetFullPath(options.Value.Directory);

    public string Root => _root;

    public string PathFor(string fileName)
    {
        if (!CrmImportFiles.IsValidFileName(fileName))
        {
            throw new InvalidOperationException("The file name is not a valid import file name.");
        }

        var path = Path.GetFullPath(Path.Combine(_root, fileName));
        if (!path.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The import path resolved outside the import directory.");
        }

        return path;
    }
}
