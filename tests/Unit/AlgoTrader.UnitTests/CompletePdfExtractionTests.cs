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
    [TestCase(true, false, 0)]
    [TestCase(false, false, 1)]
    [TestCase(true, true, 1)]
    public async Task ExtractAsync_RecognizedFedSeal_OnlyNativeTextAndKnownDecorationsCanBeComplete(bool nativeText, bool unknownImage, int expectedPending)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(600, 800);
        if (nativeText)
        {
            page.AddText("Complete native monetary policy announcement.", 10, new PdfPoint(20, 500), font);
        }
        page.AddJpeg(File.ReadAllBytes(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "FedSeal.jpg")), new PdfRectangle(20, 600, 80, 660));
        if (unknownImage)
        {
            page.AddPng(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAQAAAAECAIAAAAmkwkpAAAADElEQVR4nGNgIB0AAAA0AAF2Xq7DAAAAAElFTkSuQmCC"), new PdfRectangle(20, 100, 80, 160));
        }

        var result = await new PdfTextExtraction().ExtractAsync(builder.Build(), CancellationToken.None);

        Assert.That(result.Manifest.OcrPendingPages, Is.EqualTo(expectedPending));
        Assert.That(result.Text.Contains("monetary policy", StringComparison.Ordinal), Is.EqualTo(nativeText));
    }

    [TestCase(true, "engine-v1", "ocr_extracted")]
    [TestCase(false, "engine-v1", "ocr_required")]
    [TestCase(true, "unproven-engine", "ocr_required")]
    public async Task ExtractAsync_OcrProvider_RequiresCompleteTextAndMatchingEngineVersion(bool complete, string returnedVersion, string outcome)
    {
        var builder = new PdfDocumentBuilder();
        builder.AddPage(200, 200);
        var engine = new PdfFixtureOcr("engine-v1", new("Full recognized economic table", complete, returnedVersion));

        var extraction = await new PdfTextExtraction(ocr: engine).ExtractAsync(builder.Build(), CancellationToken.None);

        Assert.That(extraction.Manifest.Pages.Single().Outcome, Is.EqualTo(outcome));
        Assert.That(extraction.Manifest.OcrPendingPages, Is.EqualTo(outcome == "ocr_required" ? 1 : 0));
        Assert.That(extraction.Text, Is.EqualTo(outcome == "ocr_extracted" ? "Full recognized economic table" : ""));
    }

    [Test]
    public async Task ExtractAsync_PageAndByteProfilesOrOcrFailure_PreservesExplicitGapsAndPropagatesCancellation()
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        builder.AddPage(200, 200).AddText("First report page", 10, new PdfPoint(10, 100), font);
        builder.AddPage(200, 200);
        var bytes = builder.Build();

        var pageBound = await new PdfTextExtraction(new AlgoTrader.Domain.PdfExtractionOptions { MaximumPages = 1 }).ExtractAsync(bytes, CancellationToken.None);
        var byteBound = await new PdfTextExtraction(new AlgoTrader.Domain.PdfExtractionOptions { MaximumTextBytes = 1 }).ExtractAsync(bytes, CancellationToken.None);
        var engineFailure = await new PdfTextExtraction(ocr: new PdfFixtureOcr("v1", new("", false, "v1"), true)).ExtractAsync(bytes, CancellationToken.None);

        Assert.That(pageBound.Manifest.Truncated, Is.True);
        Assert.That(pageBound.Manifest.TotalPages, Is.EqualTo(2));
        Assert.That(pageBound.Manifest.ProcessedPages, Is.EqualTo(1));
        Assert.That(byteBound.Manifest.Truncated, Is.True);
        Assert.That(byteBound.Manifest.ProcessedPages, Is.Zero);
        Assert.That(engineFailure.Manifest.FailedPages, Is.EqualTo(1));
        Assert.That(engineFailure.Text, Does.Contain("First report page"));
        Assert.ThrowsAsync<ArgumentException>(() => new PdfTextExtraction(new AlgoTrader.Domain.PdfExtractionOptions { MaximumPages = 0 }).ExtractAsync(bytes, CancellationToken.None));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.ThrowsAsync<OperationCanceledException>(() => new PdfTextExtraction().ExtractAsync(bytes, cancelled.Token));
    }
}
