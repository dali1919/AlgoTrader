using System.Net;
using System.Text;
using AlgoTrader.Infrastructure;

namespace AlgoTrader.UnitTests;

public sealed class DocumentRawCaptureTests
{
    [Test]
    public async Task FetchDocumentAsync_HtmlResponse_RetainsExactBytesAndEffectiveUrl()
    {
        const string html = "<html><body><p>Exact policy statement.</p></body></html>";
        var bytes = Encoding.UTF8.GetBytes(html);
        using var http = new HttpClient(new ResponseHandler(HttpStatusCode.OK, bytes, "text/html"));

        var result = await new SafePageFetcher(http).FetchDocumentAsync("https://www.federalreserve.gov/example.htm", null, null, CancellationToken.None);

        Assert.That(result.Text, Does.Contain("Exact policy statement."));
        Assert.That(result.RawBytes, Is.EqualTo(bytes));
        Assert.That(result.RawComplete, Is.True);
        Assert.That(result.HttpStatus, Is.EqualTo(200));
        Assert.That(result.ResponseUrl, Is.EqualTo("https://www.federalreserve.gov/example.htm"));
    }

    [Test]
    public async Task FetchDocumentAsync_InvalidPdf_KeepsRawBytesForFailedExtraction()
    {
        var bytes = Encoding.UTF8.GetBytes("%PDF-invalid-content");
        using var http = new HttpClient(new ResponseHandler(HttpStatusCode.OK, bytes, "application/pdf"));

        var result = await new SafePageFetcher(http).FetchDocumentAsync("https://www.federalreserve.gov/example.pdf", null, null, CancellationToken.None);

        Assert.That(result.Success, Is.False);
        Assert.That(result.RawBytes, Is.EqualTo(bytes));
        Assert.That(result.RawComplete, Is.True);
        Assert.That(result.Error, Does.StartWith("PdfParse:"));
    }

    [Test]
    public async Task FetchDocumentAsync_NotModified_DoesNotInventRawBytes()
    {
        using var http = new HttpClient(new ResponseHandler(HttpStatusCode.NotModified, [], "text/html"));

        var result = await new SafePageFetcher(http).FetchDocumentAsync("https://www.federalreserve.gov/example.htm", null, null, CancellationToken.None);

        Assert.That(result.NotModified, Is.True);
        Assert.That(result.RawBytes, Is.Null);
        Assert.That(result.HttpStatus, Is.EqualTo(304));
        Assert.That(result.RawComplete, Is.False);
    }

    [Test]
    public async Task FetchDocumentAsync_UnsolicitedPartialContent_IsNotACompleteCaptureOrExtraction()
    {
        var bytes = Encoding.UTF8.GetBytes("<p>Partial document text.</p>");
        using var http = new HttpClient(new ResponseHandler(HttpStatusCode.PartialContent, bytes, "text/html"));

        var result = await new SafePageFetcher(http).FetchDocumentAsync("https://www.federalreserve.gov/example.htm", null, null, CancellationToken.None);

        Assert.That(result.RawBytes, Is.EqualTo(bytes));
        Assert.That(result.RawComplete, Is.False);
        Assert.That(result.IsPartial, Is.True);
    }

    private sealed class ResponseHandler(HttpStatusCode status, byte[] bytes, string mediaType) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(status) { Content = new ByteArrayContent(bytes) };
            response.Content.Headers.ContentType = new(mediaType);
            return Task.FromResult(response);
        }
    }
}
