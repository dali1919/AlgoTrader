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

    static readonly string[] _feeds =
    {
        "https://www.federalreserve.gov/feeds/speeches.xml",
        "https://www.federalreserve.gov/feeds/press_monetary.xml"
    };
    public async Task<IReadOnlyList<WebHit>> SearchAsync(string query, int count, CancellationToken cancellationToken)
    {
        var hits = new List<WebHit>();
        foreach (var feed in _feeds)
        {
            var xml = await http.GetStringAsync(feed, cancellationToken);
            var doc = XDocument.Parse(xml);
            foreach (var item in doc.Descendants().Where(e => e.Name.LocalName == "item"))
            {
                string Get(string name) => item.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value ?? "";
                var url = Get("link");
                if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https")
                {
                    hits.Add(new(Get("title"), url, Get("description")));
                }
            }
        }

        return hits.DistinctBy(x => x.Url).Take(Math.Clamp(count, 1, 10)).ToArray();
    }
}
