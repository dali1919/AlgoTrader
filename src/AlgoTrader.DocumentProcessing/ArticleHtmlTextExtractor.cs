using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace AlgoTrader.DocumentProcessing;

/// <summary>Extracts article text by HTML structure rather than deleting words from prose.</summary>
public static class ArticleHtmlTextExtractor
{
    private static readonly HashSet<string> NonContentTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "head", "script", "style", "noscript", "svg", "nav", "footer", "aside", "form"
    };

    private static readonly HashSet<string> NonContentRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        "navigation", "banner", "contentinfo", "complementary"
    };

    private static readonly HashSet<string> ChromeTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "skip-link", "skip-links", "skipnav", "usa-banner", "cookie-banner", "cookie-consent",
        "navbar", "site-navigation", "social", "social-links", "social-media", "share-buttons", "sharedl"
    };

    private static readonly Regex Whitespace = new(@"\s+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    public static string ExtractText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return string.Empty;
        }

        var document = new HtmlDocument();
        document.LoadHtml(html);
        // Snapshot nodes before removal; nested wrappers must disappear as a whole.
        foreach (var node in document.DocumentNode.Descendants().ToArray())
        {
            if (node.NodeType == HtmlNodeType.Comment || IsChrome(node))
            {
                node.Remove();
            }
        }

        var root = document.DocumentNode.SelectSingleNode("//main | //*[@role='main']")
            ?? document.DocumentNode.SelectSingleNode("//article")
            ?? document.DocumentNode.SelectSingleNode("//*[@id='article' or @id='content']")
            ?? document.DocumentNode.SelectSingleNode("//body")
            ?? document.DocumentNode;
        if (root.Name is "body" or "#document")
        {
            foreach (var header in root.Descendants("header").ToArray())
            {
                header.Remove();
            }
        }

        var text = new StringBuilder();
        foreach (var node in root.Descendants().Where(node => node.NodeType == HtmlNodeType.Text))
        {
            text.Append(' ').Append(node.InnerText);
        }

        var decoded = WebUtility.HtmlDecode(text.ToString()).Replace('\uFEFF', ' ');
        return Whitespace.Replace(decoded, " ").Trim();
    }

    private static bool IsChrome(HtmlNode node)
    {
        if (NonContentTags.Contains(node.Name) || NonContentRoles.Contains(node.GetAttributeValue("role", ""))
            || node.Attributes["hidden"] is not null || node.GetAttributeValue("aria-hidden", "").Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var tokens = (node.GetAttributeValue("class", "") + " " + node.GetAttributeValue("id", ""))
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return tokens.Any(ChromeTokens.Contains);
    }
}
