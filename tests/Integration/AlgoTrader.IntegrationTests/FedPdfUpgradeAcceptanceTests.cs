using System.Net;
using System.Net.Http.Headers;
using AlgoTrader.Application;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using UglyToad.PdfPig.Writer;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;

namespace AlgoTrader.IntegrationTests;

public sealed class FedPdfUpgradeAcceptanceTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task SynchronizeAsync_OldPdfProfile_RequiresAFullBodyBeforeRequalifyingTheVersion(bool alwaysNotModified)
    {
        await using var database = SqliteTestDatabase.Create(nameof(FedPdfUpgradeAcceptanceTests));
        const string feed = "https://www.federalreserve.gov/feeds/press_monetary.xml";
        const string url = "https://www.federalreserve.gov/policy20250101a.pdf";
        var builder = new PdfDocumentBuilder();
        builder.AddPage(600, 800).AddText("Native complete economic policy document.", 10, new PdfPoint(20, 400), builder.AddStandard14Font(Standard14Font.Helvetica));
        var pdf = builder.Build();
        var native = await new PdfTextExtraction().ExtractAsync(pdf, CancellationToken.None);
        var store = new SqliteDocumentCollectionStore(database.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);
        await DocumentCatalogFixture.SaveAsync(store, "legacy-pdf", url, native.Text, new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero),
            new(2025, 1, 2, 0, 0, 0, TimeSpan.Zero), "partial", DocumentCatalogFixture.PdfManifest(native.Text, "ocr_required"), "fed-rss-v5-full-pdf", pdf);
        var conditionalRequests = 0;
        using var http = new HttpClient(new SourceHttpResponseHandler(request =>
        {
            if (request.RequestUri!.AbsoluteUri == feed)
            {
                return new(HttpStatusCode.OK) { Content = new StringContent("<rss><channel><item><title>Policy statement</title><link>" + url + "</link><pubDate>Wed, 01 Jan 2025 00:00:00 GMT</pubDate></item></channel></rss>") };
            }
            if (request.Headers.IfNoneMatch.Count > 0)
            {
                conditionalRequests++;
            }
            if (alwaysNotModified || request.Headers.IfNoneMatch.Count > 0)
            {
                return new(HttpStatusCode.NotModified) { Content = new ByteArrayContent([]) };
            }
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(pdf) };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            response.Headers.ETag = new EntityTagHeaderValue("\"retained\"");
            return response;
        }));
        var sync = new FedRssDocumentSynchronizer(http, new SafePageFetcher(http), store, new DataHubOptions { FedRssFeeds = [feed] }, NullLogger<FedRssDocumentSynchronizer>.Instance);

        var result = await sync.SynchronizeAsync(CancellationToken.None);

        Assert.That(conditionalRequests, Is.Zero, "An old extraction profile must not bypass re-extraction via HTTP 304");
        var stored = (await store.Fed.FindExistingAsync(url, CancellationToken.None))!;
        Assert.That(stored.ExtractionStatus, Is.EqualTo(alwaysNotModified ? "partial" : "complete"));
        Assert.That(result.Errors.Length > 0, Is.EqualTo(alwaysNotModified));
        var history = await store.Catalog.ReadAsync(new(DateTimeOffset.UtcNow.AddSeconds(1), IncludeHistory: true), CancellationToken.None);
        Assert.That(history.Total, Is.EqualTo(alwaysNotModified ? 1 : 2));
        var old = history.Documents.Single(row => row.ExtractorVersion == "fed-rss-v5-full-pdf");
        Assert.That(old.Status, Is.EqualTo("partial"));
        Assert.That(old.QualityReasons, Does.Contain("OcrRequired"));
        var past = await store.Catalog.ReadAsync(new(new(2025, 1, 3, 0, 0, 0, TimeSpan.Zero)), CancellationToken.None);
        Assert.That(past.Documents.Single().VersionId, Is.EqualTo(old.VersionId));
        if (!alwaysNotModified)
        {
            var repeated = await sync.SynchronizeAsync(CancellationToken.None);
            Assert.That(repeated.UnchangedDocuments, Is.EqualTo(1));
            Assert.That(repeated.Errors, Is.Empty);
            Assert.That((await store.Catalog.ReadAsync(new(DateTimeOffset.UtcNow.AddSeconds(1), IncludeHistory: true), CancellationToken.None)).Total, Is.EqualTo(2));
        }
        Assert.That((await store.Ingestion.GetRunAsync(result.RunId!, CancellationToken.None))!.Pending, Is.Zero);
    }
}
