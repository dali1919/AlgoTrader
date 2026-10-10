using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AlgoTrader.Application;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public sealed class RssSearch(HttpClient http) : IWebSearch
{
    public decimal MaximumCostUsd => 0m;

    private static readonly string[] _fedFeeds =
    [
        "https://www.federalreserve.gov/feeds/speeches.xml",
        "https://www.federalreserve.gov/feeds/press_monetary.xml"
    ];
    private const string EcbFeed = "https://www.ecb.europa.eu/rss/press.html";

    public async Task<IReadOnlyList<WebHit>> SearchAsync(string query, int count, CancellationToken cancellationToken)
    {
        var normalizedQuery = query.ToLowerInvariant();
        string[] feeds = normalizedQuery.Contains("site:ecb.europa.eu", StringComparison.Ordinal) ||
            normalizedQuery.Contains("ecb.europa.eu", StringComparison.Ordinal)
            ? [EcbFeed]
            : normalizedQuery.Contains("site:federalreserve.gov", StringComparison.Ordinal) ||
              normalizedQuery.Contains("federalreserve.gov", StringComparison.Ordinal) ||
              normalizedQuery.Contains("federal reserve", StringComparison.Ordinal)
                ? _fedFeeds
                : [.. _fedFeeds, EcbFeed];

        // Round-robin feed results so a generic query does not let the first feed
        // consume the entire result limit before ECB entries are considered.
        var perFeed = new List<WebHit[]>();
        foreach (var feed in feeds)
        {
            var xml = await http.GetStringAsync(feed, cancellationToken);
            var doc = XDocument.Parse(xml);
            var feedHits = new List<WebHit>();
            foreach (var item in doc.Descendants().Where(e => e.Name.LocalName == "item"))
            {
                string Get(string name) => item.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value ?? "";
                var url = Get("link");
                if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
                {
                    feedHits.Add(new(Get("title"), url, Get("description")));
                }
            }

            perFeed.Add(feedHits.ToArray());
        }

        var hits = new List<WebHit>();
        var maximum = Math.Clamp(count, 1, 10);
        for (int index = 0; hits.Count < maximum; index++)
        {
            bool found = false;
            foreach (var feedHits in perFeed)
            {
                if (index < feedHits.Length)
                {
                    hits.Add(feedHits[index]);
                    found = true;
                    if (hits.Count == maximum)
                    {
                        break;
                    }
                }
            }

            if (!found)
            {
                break;
            }
        }

        return hits.DistinctBy(x => x.Url).ToArray();
    }
}
