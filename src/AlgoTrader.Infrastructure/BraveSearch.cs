using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AlgoTrader.Application;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public sealed class BraveSearch(HttpClient http, string apiKey) : IWebSearch
{
    public async Task<IReadOnlyList<WebHit>> SearchAsync(string query, int count, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("BRAVE_API_KEY is required for paid web search");
        }

        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.search.brave.com/res/v1/web/search?q={Uri.EscapeDataString(query)}&count={count}");
        req.Headers.Add("X-Subscription-Token", apiKey);
        using var resp = await http.SendAsync(req, cancellationToken);
        resp.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cancellationToken));
        var list = new List<WebHit>();
        if (json.RootElement.TryGetProperty("web", out var web) && web.TryGetProperty("results", out var results))
        {
            foreach (var r in results.EnumerateArray())
            {
                var title = r.GetProperty("title").GetString() ?? "";
                var url = r.GetProperty("url").GetString() ?? "";
                var desc = r.TryGetProperty("description", out var d) ? d.GetString() : null;
                list.Add(new(title, url, desc));
            }
        }

        return list;
    }
}
