using System.Globalization;
using System.Text;
using Parley.Campaigns.Shared;

namespace Parley.Campaigns.Features.Campaigns.Copy;

/// <summary>
/// Resolves the name of a copied campaign. A caller-supplied name wins; otherwise the localized copy format is applied to
/// the source name and the base name is shortened so the result fits the campaign name limit without splitting a text
/// element (for example a surrogate pair).
/// </summary>
public static class CampaignCopyNaming
{
    public static string Resolve(string sourceName, string? requestedName, string copyNameFormat)
    {
        ArgumentNullException.ThrowIfNull(sourceName);
        ArgumentNullException.ThrowIfNull(copyNameFormat);

        if (!string.IsNullOrWhiteSpace(requestedName))
        {
            return requestedName.Trim();
        }

        var suffixLength = string.Format(CultureInfo.InvariantCulture, copyNameFormat, string.Empty).Length;
        var maximumBaseLength = Math.Max(0, CampaignsLimits.NameMaximumLength - suffixLength);
        var baseName = Truncate(sourceName.Trim(), maximumBaseLength);
        var formatted = string.Format(CultureInfo.InvariantCulture, copyNameFormat, baseName);
        return Truncate(formatted, CampaignsLimits.NameMaximumLength);
    }

    private static string Truncate(string value, int maximumLength)
    {
        if (value.Length <= maximumLength)
        {
            return value;
        }

        if (maximumLength == 0)
        {
            return string.Empty;
        }

        var textInfo = new StringInfo(value);
        var builder = new StringBuilder(maximumLength);
        for (var index = 0; index < textInfo.LengthInTextElements; index++)
        {
            var element = textInfo.SubstringByTextElements(index, 1);
            if (builder.Length + element.Length > maximumLength)
            {
                break;
            }

            builder.Append(element);
        }

        return builder.ToString();
    }
}
