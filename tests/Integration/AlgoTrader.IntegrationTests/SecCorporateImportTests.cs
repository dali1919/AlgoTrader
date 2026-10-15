using AlgoTrader.Application.Ports;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.IntegrationTests;

public sealed class SecCorporateImportTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task ImportAsync_OfficialReport_PersistsFullTextNativeFactsAndCachesSharedReport(bool externalStorage)
    {
        await using var database = SqliteTestDatabase.Create(nameof(SecCorporateImportTests));
        var reportRequests = 0;
        using var http = new HttpClient(new SourceHttpResponseHandler(request =>
        {
            Assert.That(request.Headers.UserAgent.ToString(), Does.Contain("research@example.org"));
            var url = request.RequestUri!.AbsoluteUri;
            if (url.Contains("submissions/", StringComparison.Ordinal))
            {
                return new(HttpStatusCode.OK) { Content = new StringContent(Submissions, System.Text.Encoding.UTF8, "application/json") };
            }
            if (url.Contains("companyfacts/", StringComparison.Ordinal))
            {
                return new(HttpStatusCode.OK) { Content = new StringContent(Facts, System.Text.Encoding.UTF8, "application/json") };
            }
            reportRequests++;
            return new(HttpStatusCode.OK) { Content = new StringContent("<html><body><article><p>" + new string('a', 110000) + " FINAL_FINANCIAL_TABLE</p></article></body></html>", System.Text.Encoding.UTF8, "text/html") };
        }));
        await new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance).InitializeAsync(CancellationToken.None);
        var source = new SqliteCorporateReportStore(database.ConnectionString);
        await source.InitializeAsync(CancellationToken.None);
        var observed = new ObservedSecReportPersistence(new SqliteSecReportPersistence(database.ConnectionString,
            new DocumentTextStorageOptions { EnableExternalTextWrites = externalStorage }));
        using var services = new ServiceCollection().AddSingleton<ISecReportPersistence>(observed)
            .AddSingleton(http).AddSingleton(new SecSourceOptions { ContactUserAgent = "AlgoTrader/1.0 research@example.org" })
            .AddTransient<SecCorporateReportImporter>().BuildServiceProvider();
        var importer = services.GetRequiredService<SecCorporateReportImporter>();

        var imported = await importer.ImportAsync("0000320193", CancellationToken.None);
        var replayed = await importer.ImportAsync("0000320193", CancellationToken.None);

        Assert.That(imported.Errors, Is.Empty);
        Assert.That(imported.Reports, Has.Length.EqualTo(1));
        Assert.That(imported.Reports[0].Facts.Single().Value, Is.EqualTo(1000));
        Assert.That(imported.Reports[0].Facts.Single().Unit, Is.EqualTo("USD"));
        Assert.That((await new VerifiedDocumentContentReader(database.ConnectionString).GetDescriptorAsync(imported.Reports[0].TextVersionId, CancellationToken.None)).StorageMode,
            Is.EqualTo(externalStorage ? "external" : "inline"));
        Assert.That(await new VerifiedDocumentContentReader(database.ConnectionString).ReadTextAsync(imported.Reports[0].TextVersionId, CancellationToken.None), Does.EndWith("FINAL_FINANCIAL_TABLE"));
        Assert.That(reportRequests, Is.EqualTo(1));
        Assert.That(observed.FilingWrites, Is.EqualTo(1));
        Assert.That(observed.ReportWrites, Is.EqualTo(1));
        Assert.That(replayed.Reports[0].Id, Is.EqualTo(imported.Reports[0].Id));
        Assert.That((await new SqliteDocumentIngestionStore(database.ConnectionString).GetRunAsync(imported.RunId, CancellationToken.None))!.Pending, Is.Zero);
        Assert.ThrowsAsync<ArgumentException>(() => importer.ImportAsync("320193", CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => new SecCorporateReportImporter(http, new SqliteSecReportPersistence(database.ConnectionString), new SecSourceOptions()).ImportAsync("0000320193", CancellationToken.None));
    }

    [TestCase(429)]
    [TestCase(404)]
    public async Task ImportAsync_OfficialApiUnavailable_RecordsGapAndNeverSynthesizesReport(int status)
    {
        await using var database = SqliteTestDatabase.Create(nameof(SecCorporateImportTests));
        using var http = new HttpClient(new SourceHttpResponseHandler(_ => new((HttpStatusCode)status) { Content = new StringContent("unavailable") }));
        await new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance).InitializeAsync(CancellationToken.None);
        await new SqliteCorporateReportStore(database.ConnectionString).InitializeAsync(CancellationToken.None);
        var importer = new SecCorporateReportImporter(http, new SqliteSecReportPersistence(database.ConnectionString), new SecSourceOptions { ContactUserAgent = "AlgoTrader/1.0 research@example.org" });

        var result = await importer.ImportAsync("0000320193", CancellationToken.None);

        Assert.That(result.Reports, Is.Empty);
        Assert.That(result.Errors, Has.Length.EqualTo(1));
        var run = await new SqliteDocumentIngestionStore(database.ConnectionString).GetRunAsync(result.RunId, CancellationToken.None);
        Assert.That(run!.Pending, Is.Zero);
        Assert.That(run.Quarantined, Is.EqualTo(1));
    }

    private const string Submissions = """
        {"cik":"0000320193","filings":{"recent":{"accessionNumber":["0000320193-24-000123"],"form":["10-K"],"filingDate":["2024-11-01"],"primaryDocument":["report.htm"],"acceptanceDateTime":["2024-11-01T20:00:00Z"],"reportDate":["2024-09-30"]}}}
        """;
    private const string Facts = """
        {"cik":320193,"facts":{"us-gaap":{"Assets":{"units":{"USD":[{"val":1000,"end":"2024-09-30","accn":"0000320193-24-000123","filed":"2024-11-01"}]}}}}}
        """;
}
