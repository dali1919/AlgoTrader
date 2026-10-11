using System.Net;
using System.Text;
using AlgoTrader.Infrastructure;
using NUnit.Framework;

namespace AlgoTrader.UnitTests;

public sealed class SafePageFetcherTests
{
    [Test]
    public async Task FetchTextAsync_FederalReservePage_ExtractsArticleAndKeepsFullBody()
    {
        const string articleTitle = "Federal Reserve speech";
        const string startMarker = "ARTICLE_START_MARKER";
        const string endMarker = "ARTICLE_END_MARKER";
        var longBody = string.Concat(Enumerable.Repeat(
            "<p>Federal Reserve policy and financial stability remain important. </p>",
            300));
        var html = $"""
            <html>
              <body>
                <header><div>Skip to main content Stay Connected</div></header>
                <nav><div>Submit Search Button</div></nav>
                <div id="article">
                  <h1>{articleTitle}</h1>
                  <div class="speech-body">
                    <p>{startMarker}</p>
                    {longBody}
                    <p>{endMarker}</p>
                  </div>
                </div>
                <footer>Federal Reserve social links</footer>
              </body>
            </html>
            """;
        using var client = new HttpClient(new StubHttpMessageHandler(html));
        var fetcher = new SafePageFetcher(client);

        var text = await fetcher.FetchTextAsync(
            "https://www.federalreserve.gov/newsevents/speech/test.htm",
            CancellationToken.None);

        Assert.That(text, Is.Not.Null);
        Assert.That(text, Does.Contain(articleTitle));
        Assert.That(text, Does.Contain(startMarker));
        Assert.That(text, Does.Contain(endMarker));
        Assert.That(text!.Length, Is.GreaterThan(12_000));
        Assert.That(text, Does.Not.Contain("Skip to main content"));
        Assert.That(text, Does.Not.Contain("Stay Connected"));
        Assert.That(text, Does.Not.Contain("Submit Search Button"));
        Assert.That(text, Does.Not.Contain("Federal Reserve social links"));
    }

    private sealed class StubHttpMessageHandler(string responseBody) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseBody, Encoding.UTF8, "text/html")
            });
        }
    }
}
