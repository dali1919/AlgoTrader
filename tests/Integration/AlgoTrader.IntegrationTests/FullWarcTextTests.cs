using AlgoTrader.HostV6;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class FullWarcTextTests
{
    [Test]
    public void ExtractReadableText_AnalysisPreviewLimit_PreservesFullStoredArticle()
    {
        var html = "<article><p>" + new string('a', 110000) + " LAST_PARAGRAPH</p></article>";

        var text = CommonCrawlWarcReader.ExtractReadableText(html, 1000);

        Assert.That(text, Does.EndWith("LAST_PARAGRAPH"));
        Assert.That(text.Length, Is.GreaterThan(100000));
    }
    [TestCase("Content-Length: 500\r\n", "", "<article>short</article>")]
    [TestCase("", "", "<article>unproven length</article>")]
    [TestCase("Content-Length: 113\r\n", "Transfer-Encoding: chunked\r\n", "<article>short</article>")]
    public void ParseHtmlPayload_TruncatedOrUnprovenRecord_RejectsCompleteness(string warcLength, string extraHttpHeaders, string html)
    {
        var raw = System.Text.Encoding.UTF8.GetBytes("WARC/1.0\r\nWARC-Type: response\r\n" + warcLength
            + "\r\nHTTP/1.1 200 OK\r\nContent-Type: text/html\r\n" + extraHttpHeaders + "\r\n" + html);

        Assert.Throws<System.IO.InvalidDataException>(() => CommonCrawlWarcReader.ParseHtmlPayload(raw));
    }

    [Test]
    public void ParseHtmlPayload_HttpDeclaredBodyLongerThanCapture_RejectsTruncatedArticle()
    {
        var block = "HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: 999\r\n\r\n<article>short</article>";
        var raw = System.Text.Encoding.UTF8.GetBytes("WARC/1.0\r\nWARC-Type: response\r\nContent-Length: " + System.Text.Encoding.UTF8.GetByteCount(block) + "\r\n\r\n" + block);

        Assert.Throws<System.IO.InvalidDataException>(() => CommonCrawlWarcReader.ParseHtmlPayload(raw));
    }
}
