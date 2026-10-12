using System.Net;
using System.Text;
using System.Net.Http.Headers;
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


    [Test]
    public async Task FetchDocumentAsync_BeigeBook_PreservesPublicationDateHeadingOutsideArticle()
    {
        const string heading = "Beige Book - January 18, 2017";
        const string html = """
            <html><body>
              <main>
                <h1>Beige Book - January 18, 2017</h1>
                <div id="article">
                  <h2>National Summary</h2>
                  <p>Economic activity continued to expand at a modest pace.</p>
                </div>
              </main>
            </body></html>
            """;
        var fetcher = new SafePageFetcher(new HttpClient(new StubHttpMessageHandler(html)));

        var result = await fetcher.FetchDocumentAsync(
            "https://www.federalreserve.gov/monetarypolicy/beigebook201701.htm",
            null,
            null,
            CancellationToken.None);

        Assert.That(result.Success, Is.True);
        Assert.That(result.Text, Does.StartWith(heading));
        Assert.That(result.Text, Does.Contain("National Summary"));
    }

    [Test]
    public async Task FetchDocumentAsync_FederalReserveArchivePage_ExtractsMoreThanFiftyLinks()
    {
        var links = string.Concat(Enumerable.Range(0, 75)
            .Select(index => $"<a href=\"/newsevents/pressreleases/other{index}.htm\">Release {index}</a>"));
        var html = $"<html><body><div id=\"article\"><h1>Archive</h1>{links}</div></body></html>";
        using var client = new HttpClient(new StubHttpMessageHandler(html));
        var fetcher = new SafePageFetcher(client);

        var result = await fetcher.FetchDocumentAsync(
            "https://www.federalreserve.gov/newsevents/pressreleases/2026-press.htm",
            null,
            null,
            CancellationToken.None);

        Assert.That(result.Success, Is.True);
        Assert.That(result.Links, Has.Count.EqualTo(75));
    }

    [Test]
    public async Task FetchDocumentAsync_FederalReserveArchiveWithoutArticleContainer_ExtractsLinks()
    {
        const string html = """
            <html><body>
              <main>
                <h1>FOMC historical materials</h1>
                <a href="/monetarypolicy/fomchistorical2020.htm">2020</a>
                <a href="/monetarypolicy/fomcminutes20200129.htm">Minutes (Released February 19, 2020)</a>
              </main>
            </body></html>
            """;
        var fetcher = new SafePageFetcher(new HttpClient(new StubHttpMessageHandler(html)));

        var result = await fetcher.FetchDocumentAsync(
            "https://www.federalreserve.gov/monetarypolicy/fomc_historical_year.htm",
            null,
            null,
            CancellationToken.None);

        Assert.That(result.Success, Is.True);
        Assert.That(result.Links.Select(link => link.Url), Is.EquivalentTo(new[]
        {
            "https://www.federalreserve.gov/monetarypolicy/fomchistorical2020.htm",
            "https://www.federalreserve.gov/monetarypolicy/fomcminutes20200129.htm"
        }));
    }

    [Test]
    public async Task FetchDocumentAsync_ExtractsPrimaryLinksAndHttpValidators()
    {
        const string html = """
            <html><body>
              <div id="article">
                <h1>FOMC minutes</h1>
                <a href="/monetarypolicy/fomcminutes.htm">HTML</a>
                <a href="/monetarypolicy/files/fomcminutes.pdf#mainNav">PDF</a>
                <a href="/monetarypolicy/files/fomcminutes.pdf#content">PDF duplicate</a>
                <a href="https://example.invalid/private.pdf">External PDF</a>
              </div>
            </body></html>
            """;
        var handler = new ResponseHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(html, Encoding.UTF8, "text/html")
            };
            response.Headers.ETag = new EntityTagHeaderValue("\"fed-v1\"");
            response.Content.Headers.LastModified = new DateTimeOffset(2026, 10, 11, 12, 0, 0, TimeSpan.Zero);
            return response;
        });
        var fetcher = new SafePageFetcher(new HttpClient(handler));

        var result = await fetcher.FetchDocumentAsync(
            "https://www.federalreserve.gov/monetarypolicy/announcement.htm",
            null,
            null,
            CancellationToken.None);

        Assert.That(result.Success, Is.True);
        Assert.That(result.Text, Does.Contain("FOMC minutes"));
        Assert.That(result.Links, Has.Count.EqualTo(2));
        Assert.That(result.Links.Select(link => link.Label), Is.EquivalentTo(new[] { "HTML", "PDF" }));
        Assert.That(result.Links.Single(link => link.Label == "PDF").Url,
            Is.EqualTo("https://www.federalreserve.gov/monetarypolicy/files/fomcminutes.pdf"));
        Assert.That(result.EntityTag, Is.EqualTo("\"fed-v1\""));
    }

    [Test]
    public async Task FetchDocumentAsync_NotModifiedSendsCachedValidators()
    {
        var handler = new ResponseHandler(request =>
        {
            Assert.That(request.Headers.IfNoneMatch, Has.Count.EqualTo(1));
            Assert.That(request.Headers.IfNoneMatch.Single().Tag, Is.EqualTo("\"fed-v1\""));
            Assert.That(request.Headers.IfModifiedSince, Is.Not.Null);
            return new HttpResponseMessage(HttpStatusCode.NotModified)
            {
                Content = new StringContent(string.Empty)
            };
        });
        var fetcher = new SafePageFetcher(new HttpClient(handler));

        var result = await fetcher.FetchDocumentAsync(
            "https://www.federalreserve.gov/monetarypolicy/announcement.htm",
            "\"fed-v1\"",
            new DateTimeOffset(2026, 10, 10, 12, 0, 0, TimeSpan.Zero),
            CancellationToken.None);

        Assert.That(result.Success, Is.True);
        Assert.That(result.NotModified, Is.True);
        Assert.That(result.Text, Is.Null);
    }

    [Test]
    public async Task FetchDocumentAsync_FollowsSafeRedirects()
    {
        var requests = new List<string>();
        var handler = new ResponseHandler(request =>
        {
            requests.Add(request.RequestUri!.AbsoluteUri);
            return requests.Count == 1
                ? new HttpResponseMessage(HttpStatusCode.Found)
                {
                    Headers = { Location = new Uri("/new.htm", UriKind.Relative) }
                }
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("<html><body><main>Redirected Fed article</main></body></html>",
                        Encoding.UTF8, "text/html")
                };
        });
        var fetcher = new SafePageFetcher(new HttpClient(handler));

        var result = await fetcher.FetchDocumentAsync(
            "https://www.federalreserve.gov/old.htm", null, null, CancellationToken.None);

        Assert.That(result.Success, Is.True);
        Assert.That(result.Text, Does.Contain("Redirected Fed article"));
        Assert.That(requests, Is.EqualTo(new[]
        {
            "https://www.federalreserve.gov/old.htm",
            "https://www.federalreserve.gov/new.htm"
        }));
    }

    [Test]
    public async Task FetchDocumentAsync_UpgradesLegacyFedHttpRedirectToHttps()
    {
        var requests = new List<string>();
        var handler = new ResponseHandler(request =>
        {
            requests.Add(request.RequestUri!.AbsoluteUri);
            return requests.Count == 1
                ? new HttpResponseMessage(HttpStatusCode.Found)
                {
                    Headers = { Location = new Uri("http://www.federalreserve.gov/legacy.htm") }
                }
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("<html><body><main>Legacy Fed page</main></body></html>",
                        Encoding.UTF8, "text/html")
                };
        });
        var fetcher = new SafePageFetcher(new HttpClient(handler));

        var result = await fetcher.FetchDocumentAsync(
            "https://www.federalreserve.gov/old.htm", null, null, CancellationToken.None);

        Assert.That(result.Success, Is.True);
        Assert.That(requests, Is.EqualTo(new[]
        {
            "https://www.federalreserve.gov/old.htm",
            "https://www.federalreserve.gov/legacy.htm"
        }));
    }

    [Test]
    public async Task FetchDocumentAsync_RejectsRedirectOutsideAllowedHosts()
    {
        var fetcher = new SafePageFetcher(new HttpClient(new ResponseHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.Redirect)
            {
                Headers = { Location = new Uri("https://example.invalid/collect") }
            })));

        var result = await fetcher.FetchDocumentAsync(
            "https://www.federalreserve.gov/old.htm", null, null, CancellationToken.None);

        Assert.That(result.Success, Is.False);
        Assert.That(result.Error, Is.EqualTo("DisallowedRedirect"));
    }

    [Test]
    public async Task FetchDocumentAsync_MalformedPdfReturnsStructuredFailure()
    {
        var handler = new ResponseHandler(_ =>
        {
            var content = new ByteArrayContent(Encoding.ASCII.GetBytes("%PDF-1.7\\nmalformed"));
            content.Headers.ContentType =
                new System.Net.Http.Headers.MediaTypeHeaderValue("application/pdf");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });
        var fetcher = new SafePageFetcher(new HttpClient(handler));

        var result = await fetcher.FetchDocumentAsync(
            "https://www.federalreserve.gov/monetarypolicy/files/broken.pdf",
            null,
            null,
            CancellationToken.None);

        Assert.That(result.Success, Is.False);
        Assert.That(result.Error, Does.StartWith("PdfParse:"));
    }

    [Test]
    public async Task FetchDocumentAsync_AcceptsHtmlLargerThanLegacyLimit()
    {
        var html = $"<html><body><main><p>{new string('x', 1_100_000)}</p></main></body></html>";
        var fetcher = new SafePageFetcher(new HttpClient(new StubHttpMessageHandler(html)));

        var result = await fetcher.FetchDocumentAsync(
            "https://www.federalreserve.gov/large.htm", null, null, CancellationToken.None);

        Assert.That(result.Success, Is.True);
        Assert.That(result.Text, Has.Length.EqualTo(1_100_000));
    }

    private sealed class ResponseHandler(
        Func<HttpRequestMessage, HttpResponseMessage> responseFactory) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(responseFactory(request));
        }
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
