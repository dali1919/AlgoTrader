using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AlgoTrader.Application;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public sealed class SafePageFetcher(HttpClient http) : IWebDocumentFetcher
{
    static bool Allowed(Uri u)
    {
        if (u.Scheme != "https" || u.Port != 443 || !string.IsNullOrEmpty(u.UserInfo))
        {
            return false;
        }

        var h = u.DnsSafeHost.ToLowerInvariant();
        return h == "federalreserve.gov" || h.EndsWith(".federalreserve.gov") || h == "ecb.europa.eu" || h.EndsWith(".ecb.europa.eu") || h == "bls.gov" || h.EndsWith(".bls.gov") || h == "europa.eu" || h.EndsWith(".europa.eu");
    }

    public async Task<string?> FetchTextAsync(string url, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !Allowed(uri))
        {
            return null;
        }

        using var resp = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!resp.IsSuccessStatusCode)
        {
            return null;
        }

        var mime = resp.Content.Headers.ContentType?.MediaType ?? "";
        if (!mime.Contains("html") && !mime.Contains("text"))
        {
            return null;
        }

        if (resp.Content.Headers.ContentLength > 1_000_000)
        {
            return null;
        }

        await using var stream = await resp.Content.ReadAsStreamAsync(cancellationToken);
        using var mem = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (mem.Length + read > 1_000_000)
            {
                return null;
            }

            mem.Write(buffer, 0, read);
        }

        var html = System.Text.Encoding.UTF8.GetString(mem.ToArray());
        html = Regex.Replace(html, @"(?is)<(script|style|nav|footer|header)\b[^>]*>.*?</\1>", " ");
        html = Regex.Replace(html, @"(?is)<[^>]+>", " ");
        html = WebUtility.HtmlDecode(html);
        html = Regex.Replace(html, @"\s+", " ").Trim();
        return html.Length > 12000 ? html[..12000] : html;
    }
}
