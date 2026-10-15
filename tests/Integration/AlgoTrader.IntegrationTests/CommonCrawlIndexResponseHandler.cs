using System.Net;
using System.Text;

namespace AlgoTrader.IntegrationTests;

internal sealed class CommonCrawlIndexResponseHandler(string rows, bool missing) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (path == "/fail")
        {
            throw new HttpRequestException("Fixture transport failure");
        }
        var status = path == "/partial" ? HttpStatusCode.PartialContent : missing && path != "/collinfo.json" ? HttpStatusCode.NotFound : HttpStatusCode.OK;
        var body = path == "/collinfo.json"
            ? "[{\"id\":\"CC-MAIN-2020\",\"cdx-api\":\"https://index.commoncrawl.org/CC-MAIN-2020-index\"},{\"id\":\"unsafe\",\"cdx-api\":\"https://example.org/index\"}]"
            : rows;
        if (!missing && request.RequestUri.Query.Contains("showNumPages=true", StringComparison.Ordinal))
        {
            body = "{\"pages\":1}";
        }
        return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }
}
