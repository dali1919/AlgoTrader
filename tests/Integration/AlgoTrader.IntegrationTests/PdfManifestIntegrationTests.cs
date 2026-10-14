using AlgoTrader.Domain;
using System.Net;
using System.Net.Http.Headers;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using UglyToad.PdfPig.Writer;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;

namespace AlgoTrader.IntegrationTests;

public sealed class PdfManifestIntegrationTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task SynchronizeAsync_PdfSource_PreservesNativeTextAndSealsPageManifestTransactionally(bool scanned)
    {
        await using var database = SqliteTestDatabase.Create(nameof(PdfManifestIntegrationTests));
        const string url = "https://www.federalreserve.gov/files/report.pdf";
        const string feed = "https://www.federalreserve.gov/feeds/test.xml";
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
                var page = builder.AddPage(600, 600);
        if (!scanned)
        {
            page.AddText("Skip to main content Financial table FINAL_PAGE", 10, new PdfPoint(10, 100), font);
        }
        var bytes = builder.Build();
        using var http = new HttpClient(new SourceHttpResponseHandler(request =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK);
            response.Content = request.RequestUri!.AbsoluteUri == feed
                ? new StringContent("<rss><channel><item><title>Economic report</title><link>" + url + "</link><pubDate>Wed, 01 Jan 2025 00:00:00 GMT</pubDate></item></channel></rss>")
                : new ByteArrayContent(bytes);
            response.Content.Headers.ContentType = new MediaTypeHeaderValue(request.RequestUri.AbsoluteUri == feed ? "application/rss+xml" : "application/pdf");
            return response;
        }));
        await new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance).InitializeAsync(CancellationToken.None);
        var native = await new SafePageFetcher(http).FetchDocumentAsync(url, null, null, CancellationToken.None);
        var sync = new FedRssDocumentSynchronizer(http, new SafePageFetcher(http), new SqliteDocumentCollectionStore(database.ConnectionString), new DataHubOptions { FedRssFeeds = [feed] }, NullLogger<FedRssDocumentSynchronizer>.Instance);

        var result = await sync.SynchronizeAsync(CancellationToken.None);
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT document_id || ':extraction:' || id FROM document_extraction_versions WHERE source_url=$url ORDER BY id DESC LIMIT 1";
        command.Parameters.AddWithValue("$url", url);
        var id = (string)(await command.ExecuteScalarAsync())!;

        Assert.That(result.Errors.Length == 0, Is.EqualTo(!scanned));
        Assert.That(await new VerifiedDocumentContentReader(database.ConnectionString).ReadTextAsync(id, CancellationToken.None), Is.EqualTo(native.Text ?? ""));
        var manifest = await new SqliteDocumentManifestReader(database.ConnectionString).ReadManifestAsync(id, CancellationToken.None);
        Assert.That(await new AlgoTrader.Host.Controllers.DocumentManifestController(new SqliteDocumentManifestReader(database.ConnectionString)).ReadAsync(id, CancellationToken.None),
            Is.TypeOf<Microsoft.AspNetCore.Mvc.OkObjectResult>());
        Assert.That(manifest, Is.Not.Null);
        Assert.That(manifest!.Pages.Single().Outcome, Is.EqualTo(scanned ? "ocr_required" : "text_extracted"));
        Assert.That(manifest.TotalPages, Is.EqualTo(1));
        var snapshots = new SqliteInputSnapshotStore(database.ConnectionString);
        await snapshots.InitializeAsync(CancellationToken.None);
        var descriptor = await new VerifiedDocumentContentReader(database.ConnectionString).GetDescriptorAsync(id, CancellationToken.None);
        command.CommandText = "SELECT first_available_at FROM document_extraction_versions WHERE document_id || ':extraction:' || id=$version";
        command.Parameters.AddWithValue("$version", id);
        var available = DateTimeOffset.Parse((string)(await command.ExecuteScalarAsync())!, System.Globalization.CultureInfo.InvariantCulture);
        var reference = new AnalysisDataReference("document", id, descriptor.ContentHash, available);
        var context = new AnalysisContext("pdf-input", DateTimeOffset.UtcNow.AddSeconds(1), 5, "days", "StrictObservedAsOf", "native-source-v1", ["USD"], [reference], "test-v1", new string('A', 64));
        if (scanned)
        {
            Assert.ThrowsAsync<ArgumentException>(() => snapshots.FreezeAsync(context, CancellationToken.None));
        }
        else
        {
            Assert.That((await snapshots.FreezeAsync(context, CancellationToken.None)).Context.Inputs.Single(), Is.EqualTo(reference));
            Assert.ThrowsAsync<ArgumentException>(() => snapshots.FreezeAsync(context with { RequestKey = "pdf-before-observation", AsOfUtc = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero) }, CancellationToken.None));
        }
        command.CommandText = "SELECT COUNT(*) FROM document_extraction_manifests";
        Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync()), Is.EqualTo(1));
        command.CommandText = "SELECT COUNT(*) FROM document_extraction_pages WHERE outcome=$outcome";
        command.Parameters.AddWithValue("$outcome", scanned ? "ocr_required" : "text_extracted");
        Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync()), Is.EqualTo(1));
        command.CommandText = "SELECT COUNT(*) FROM document_extraction_manifest_seals";
        Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync()), Is.EqualTo(1));
        command.CommandText = "INSERT INTO document_extraction_pages SELECT version_id,2,'text_extracted',0,0,content_hash,'native' FROM document_extraction_pages LIMIT 1";
        Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() => command.ExecuteNonQueryAsync());
        command.CommandText = "DROP TRIGGER immutable_extraction_manifest_update; UPDATE document_extraction_manifests SET configuration_hash='" + new string('B', 64) + "'";
        await command.ExecuteNonQueryAsync();
        Assert.ThrowsAsync<InvalidDataException>(() => new SqliteDocumentManifestReader(database.ConnectionString).ReadManifestAsync(id, CancellationToken.None));
        Assert.That(await new AlgoTrader.Host.Controllers.DocumentManifestController(new SqliteDocumentManifestReader(database.ConnectionString)).ReadAsync(id, CancellationToken.None),
            Is.TypeOf<Microsoft.AspNetCore.Mvc.UnprocessableEntityObjectResult>());
    }
}
