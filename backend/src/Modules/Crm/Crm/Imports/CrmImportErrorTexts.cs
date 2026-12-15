using System.Globalization;
using System.Resources;
using Parley.SharedKernel.Errors;
using Parley.SharedKernel.Localization;

namespace Parley.Crm.Imports;

/// <summary>
/// Resolves error codes to localized texts for previews and background error reports. A missing
/// or unrecognized culture falls back to English.
/// </summary>
public static class CrmImportErrorTexts
{
    private static readonly ResourceManager Resources =
        new(ErrorTextResources.BaseName, typeof(ErrorTextResources).Assembly);

    public static string Get(string code, string? cultureName)
    {
        var culture = ResolveCulture(cultureName);
        return Resources.GetString(code, culture)
            ?? Resources.GetString(code, CultureInfo.GetCultureInfo(CultureCodes.English))
            ?? code;
    }

    public static string CurrentCultureName()
    {
        var name = CultureInfo.CurrentUICulture.Name;
        return string.IsNullOrWhiteSpace(name) ? CultureCodes.English : name;
    }

    private static CultureInfo ResolveCulture(string? cultureName)
    {
        if (string.IsNullOrWhiteSpace(cultureName))
        {
            return CultureInfo.GetCultureInfo(CultureCodes.English);
        }

        try
        {
            return CultureInfo.GetCultureInfo(cultureName);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.GetCultureInfo(CultureCodes.English);
        }
    }
}
