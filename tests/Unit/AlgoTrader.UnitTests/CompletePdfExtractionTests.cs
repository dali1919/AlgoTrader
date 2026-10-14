using System.Net;
using System.Net.Http.Headers;
using AlgoTrader.Infrastructure;
using NUnit.Framework;
using UglyToad.PdfPig.Writer;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;

namespace AlgoTrader.UnitTests;

public sealed class CompletePdfExtractionTests
{
    [Test]
    public async Task FetchDocumentAsync_MoreThanFiveHundredPages_PreservesLastPageAndCompleteness()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        for (var number = 1; number <= 501; number++)
        {
            builder.AddPage(200, 200).AddText("PAGE_" + number, 10, new PdfPoint(10, 100), font);
        }
        using var http = new HttpClient(new PdfResponseHandler(builder.Build()));

        var result = await new SafePageFetcher(http).FetchDocumentAsync("https://www.federalreserve.gov/report.pdf", null, null, CancellationToken.None);

        Assert.That(result.Text, Does.Contain("PAGE_501"));
        Assert.That(result.IsPartial, Is.False);
        Assert.That(result.ExtractionManifest!.Pages, Has.Length.EqualTo(501));
        Assert.That(result.ExtractionManifest.Truncated, Is.False);
    }

    [Test]
    public async Task FetchDocumentAsync_TextAndUnverifiedEmptyPage_DoesNotClaimComplete()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        builder.AddPage(200, 200).AddText("Visible economic report", 10, new PdfPoint(10, 100), font);
        builder.AddPage(200, 200);
        using var http = new HttpClient(new PdfResponseHandler(builder.Build()));

        var result = await new SafePageFetcher(http).FetchDocumentAsync("https://www.federalreserve.gov/report.pdf", null, null, CancellationToken.None);

        Assert.That(result.Text, Does.Contain("Visible economic report"));
        Assert.That(result.IsPartial, Is.True);
        Assert.That(result.Error, Does.Contain("OcrRequired"));
    }
    [Test]
    public async Task FetchDocumentAsync_NativeTextAndEmbeddedImage_PreservesNativeTextButRequiresOcrProof()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(200, 200);
        page.AddText("Native heading", 10, new PdfPoint(10, 100), font);
        page.AddPng(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAQAAAAECAIAAAAmkwkpAAAADElEQVR4nGNgIB0AAAA0AAF2Xq7DAAAAAElFTkSuQmCC"), new PdfRectangle(10, 10, 150, 80));
        using var http = new HttpClient(new PdfResponseHandler(builder.Build()));

        var result = await new SafePageFetcher(http).FetchDocumentAsync("https://www.federalreserve.gov/mixed.pdf", null, null, CancellationToken.None);

        Assert.That(result.Text, Does.Contain("Native heading"));
        Assert.That(result.IsPartial, Is.True);
        Assert.That(result.ExtractionManifest!.OcrPendingPages, Is.EqualTo(1));
    }
}
