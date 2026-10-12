using System.Net;
using System.Text.RegularExpressions;

namespace AlgoTrader.DocumentProcessing;

/// <summary>
/// Converts fetched HTML fragments into stable plain text for indexing and analysis.
/// </summary>
public static class HtmlTextExtractor
{
    private static readonly Regex NonContentSections = new(
        @"<(script|style|noscript|svg|nav|footer)\b[^>]*>[\s\S]*?</\1\s*>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private static readonly Regex HtmlComments = new(
        @"<!--[\s\S]*?-->",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private static readonly Regex HtmlTags = new(
        @"<[^>]*>",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private static readonly Regex Whitespace = new(
        @"\s+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    /// <summary>
    /// Removes markup and non-content sections, decodes entities, and collapses whitespace.
    /// </summary>
    public static string ExtractText(string? markup)
    {
        if (string.IsNullOrWhiteSpace(markup))
        {
            return string.Empty;
        }

        var withoutComments = HtmlComments.Replace(markup, " ");
        var withoutNonContent = NonContentSections.Replace(withoutComments, " ");
        var withoutTags = HtmlTags.Replace(withoutNonContent, " ");
        var decoded = WebUtility.HtmlDecode(withoutTags);
        return Whitespace.Replace(decoded, " ").Trim();
    }
}
