using System.Net;
using System.Text;
using AlgoTrader.Infrastructure;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class RssSearchTests
{
    [Test]
    public async Task SearchAsync_EcbScopedQueryUsesEcbFeed()
    {
        var handler = new RecordingRssHandler();
        var search = new RssSearch(new HttpClient(handler));

        var results = await search.SearchAsync("site:ecb.europa.eu inflation", 5, CancellationToken.None);

        Assert.That(handler.RequestedUris, Has.Count.EqualTo(1));
        Assert.That(handler.RequestedUris[0].Host, Is.EqualTo("www.ecb.europa.eu"));
        Assert.That(results, Has.Count.EqualTo(1));
        Assert.That(results[0].Url, Does.Contain("www.ecb.europa.eu"));
    }

    [Test]
    public async Task SearchAsync_GenericQueryInterleavesFedAndEcbSources()
    {
        var handler = new RecordingRssHandler();
        var search = new RssSearch(new HttpClient(handler));

        var results = await search.SearchAsync("central bank", 3, CancellationToken.None);

        Assert.That(handler.RequestedUris, Has.Count.EqualTo(3));
        Assert.That(results.Select(result => new Uri(result.Url).Host),
            Is.EquivalentTo(new[]
            {
                "www.federalreserve.gov",
                "www.federalreserve.gov",
                "www.ecb.europa.eu"
            }));
        Assert.That(results.Any(result => result.Url.Contains("www.ecb.europa.eu", StringComparison.Ordinal)), Is.True);
    }

    private sealed class RecordingRssHandler : HttpMessageHandler
    {
        public List<Uri> RequestedUris { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Request URI is missing");
            RequestedUris.Add(uri);
            var host = uri.Host;
            var xml = $"<rss version=\"2.0\"><channel><item><title>{host}</title><link>https://{host}/entry?feed={Uri.EscapeDataString(uri.AbsolutePath)}</link><description>Central bank update</description></item></channel></rss>";
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(xml, Encoding.UTF8, "application/rss+xml")
            };
            return Task.FromResult(response);
        }
    }
}
