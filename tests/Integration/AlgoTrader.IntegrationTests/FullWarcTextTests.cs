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
}
