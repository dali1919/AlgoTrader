using AlgoTrader.DocumentProcessing;
using NUnit.Framework;

namespace AlgoTrader.DocumentProcessing.Tests;

public sealed class HtmlTextExtractorTests
{
    [Test]
    public void ExtractText_RemovesChromeScriptsAndMarkup_AndDecodesEntities()
    {
        const string html = """
            <html><head><style>.hidden { display: none; }</style></head>
            <body><nav>Navigation links</nav><main><h1>Inflation &amp; rates</h1>
            <p>Central bank &nbsp; policy update.</p></main>
            <script>ignoreThis()</script><footer>Footer links</footer></body></html>
            """;

        var result = HtmlTextExtractor.ExtractText(html);

        Assert.That(result, Is.EqualTo("Inflation & rates Central bank policy update."));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("  ")]
    public void ExtractText_EmptyInput_ReturnsEmpty(string? value)
    {
        Assert.That(HtmlTextExtractor.ExtractText(value), Is.Empty);
    }

    [Test]
    public void ContentFingerprint_IsStableAndBucketIsInRange()
    {
        const string value = "deterministic input";

        var first = ContentFingerprint.ComputeSha256Hex(value);
        var second = ContentFingerprint.ComputeSha256Hex(value);

        Assert.That(first, Is.EqualTo(second));
        Assert.That(first, Has.Length.EqualTo(64));
        Assert.That(ContentFingerprint.GetBucket(value, 100), Is.InRange(0, 99));
    }
}