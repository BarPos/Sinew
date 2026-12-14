namespace Sinew.Types;

/// <summary>What Sinew knows about locales without the .NET culture data (it runs with invariant globalization).</summary>
public static class Locales
{
    /// <summary>Languages whose numbers are written with a decimal comma, such as 12,5.</summary>
    private static readonly HashSet<string> CommaLanguages = new(StringComparer.OrdinalIgnoreCase)
    {
        "az", "be", "bg", "bs", "ca", "cs", "da", "de", "el", "es", "et", "eu", "fi", "fo", "fr", "gl", "hr", "hu", "hy",
        "id", "is", "it", "ka", "kk", "ky", "lt", "lv", "mk", "nb", "nl", "nn", "no", "pl", "pt", "ro", "ru", "sk", "sl",
        "sq", "sr", "sv", "tr", "uk", "uz", "vi",
    };

    /// <summary>Places that write a decimal point although their language usually uses a comma.</summary>
    private static readonly HashSet<string> PointRegions = new(StringComparer.OrdinalIgnoreCase)
    {
        "de-CH", "de-LI", "it-CH", "es-MX", "es-US", "es-PR", "es-DO", "es-GT", "es-HN", "es-NI", "es-PA", "es-SV",
    };

    /// <summary>True when numbers in <paramref name="locale"/> (such as "pl-PL") use a decimal comma.</summary>
    public static bool UsesDecimalComma(string locale)
    {
        string normalized = locale.Replace('_', '-');
        int dot = normalized.IndexOf('.', StringComparison.Ordinal);
        if (dot >= 0)
        {
            normalized = normalized[..dot]; // pl_PL.UTF-8
        }

        if (PointRegions.Contains(normalized))
        {
            return false;
        }

        string language = normalized.Split('-')[0];
        return CommaLanguages.Contains(language);
    }

    /// <summary>
    /// The separator a locale groups thousands with: a space for most decimal-comma languages (1 234,5),
    /// a point for some (1.234,5), a comma for decimal-point ones (1,234.5).
    /// </summary>
    public static char GroupSeparator(string locale)
    {
        if (!UsesDecimalComma(locale))
        {
            return locale.Replace('_', '-').StartsWith("de-CH", StringComparison.OrdinalIgnoreCase) ? '\'' : ',';
        }

        string language = locale.Replace('_', '-').Split('-', '.')[0].ToLowerInvariant();
        return language is "de" or "nl" or "it" or "es" or "pt" or "da" or "tr" or "id" or "vi" or "el" or "ro" or "hr" or "sl" or "sr" or "bs" or "is"
            ? '.'
            : ' ';
    }
}
