using System.Net;
using System.Text.RegularExpressions;
using AlgoTrader.Application;

namespace AlgoTrader.Infrastructure;

public sealed class SafePageFetcher(HttpClient http) : IWebDocumentFetcher
{
    private const int MaximumResponseBytes = 1_000_000;
    private static readonly Regex NonContentBlocks = new(
        @"(?is)<!--.*?-->|<(script|style|nav|footer|header|aside|noscript|button)\\b[^>]*>.*?</\\1\\s*>",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(2));
    private static readonly Regex ParagraphBreaks = new(
        @"(?is)<\\s*(?:br|/p|/h[1-6]|/li|/div|/section|/tr)\\b[^>]*>",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(2));
    private static readonly Regex Tags = new(
        @"(?is)<[^>]+>",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(2));
    private static readonly Regex Whitespace = new(
        @"[ \\t]+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(2));

    private static bool Allowed(Uri uri)
    {
        if (uri.Scheme != Uri.UriSchemeHttps || uri.Port != 443 || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return false;
        }

        var host = uri.DnsSafeHost.ToLowerInvariant();
        return host == "federalreserve.gov"
            || host.EndsWith(".federalreserve.gov", StringComparison.Ordinal)
            || host == "ecb.europa.eu"
            || host.EndsWith(".ecb.europa.eu", StringComparison.Ordinal)
            || host == "bls.gov"
            || host.EndsWith(".bls.gov", StringComparison.Ordinal)
            || host == "europa.eu"
            || host.EndsWith(".europa.eu", StringComparison.Ordinal);
    }

    public async Task<string?> FetchTextAsync(string url, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !Allowed(uri))
        {
            return null;
        }

        using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var mediaType = response.Content.Headers.ContentType?.MediaType ?? string.Empty;
        if (!mediaType.Contains("html", StringComparison.OrdinalIgnoreCase)
            && !mediaType.Contains("text", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (response.Content.Headers.ContentLength is > MaximumResponseBytes)
        {
            return null;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var memory = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (memory.Length + read > MaximumResponseBytes)
            {
                return null;
            }

            await memory.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }

        var html = System.Text.Encoding.UTF8.GetString(memory.ToArray());
        html = NonContentBlocks.Replace(html, " ");

        if (IsFederalReserveHost(uri))
        {
            html = ExtractFederalReserveArticle(html) ?? html;
        }

        html = ParagraphBreaks.Replace(html, "\\n");
        html = Tags.Replace(html, " ");
        html = WebUtility.HtmlDecode(html);

        return string.Join(
            "\\n",
            html.Split('\\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => Whitespace.Replace(line, " ").Trim())
                .Where(line => line.Length > 0));
    }

    private static bool IsFederalReserveHost(Uri uri)
    {
        var host = uri.DnsSafeHost;
        return string.Equals(host, "federalreserve.gov", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".federalreserve.gov", StringComparison.OrdinalIgnoreCase);
    }

    private static string? ExtractFederalReserveArticle(string html)
    {
        return ExtractElementById(html, "div", "article")
            ?? ExtractElementById(html, "main", "main-content")
            ?? ExtractFirstElement(html, "main")
            ?? ExtractFirstElement(html, "article");
    }

    private static string? ExtractElementById(string html, string tagName, string id)
    {
        var escapedTag = Regex.Escape(tagName);
        var escapedId = Regex.Escape(id);
        var openingTag = Regex.Match(
            html,
            $@"<{escapedTag}\\b(?=[^>]*\\bid\\s*=\\s*[""']{escapedId}[""'])[^>]*>",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(2));

        return openingTag.Success
            ? ExtractBalancedElementContent(html, tagName, openingTag)
            : null;
    }

    private static string? ExtractFirstElement(string html, string tagName)
    {
        var openingTag = Regex.Match(
            html,
            $@"<{Regex.Escape(tagName)}\\b[^>]*>",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(2));

        return openingTag.Success
            ? ExtractBalancedElementContent(html, tagName, openingTag)
            : null;
    }

    private static string? ExtractBalancedElementContent(string html, string tagName, Match openingTag)
    {
        var tokenRegex = new Regex(
            $@"</?{Regex.Escape(tagName)}\\b[^>]*>",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(2));
        var depth = 1;
        var contentStart = openingTag.Index + openingTag.Length;

        foreach (Match token in tokenRegex.Matches(html, contentStart))
        {
            if (token.Value.StartsWith("</", StringComparison.Ordinal))
            {
                depth--;
                if (depth == 0)
                {
                    return html[contentStart..token.Index];
                }
            }
            else if (!Regex.IsMatch(token.Value, @"/\\s*>$", RegexOptions.CultureInvariant))
            {
                depth++;
            }
        }

        return null;
    }
}
