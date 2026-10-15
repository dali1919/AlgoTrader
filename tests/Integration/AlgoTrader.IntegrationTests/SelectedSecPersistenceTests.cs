using System.Net;
using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.Host;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Persistence;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace AlgoTrader.IntegrationTests;

public sealed class SelectedSecPersistenceTests
{
    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public async Task ImportAsync_SelectedEquityOwner_RetainsReportJournalExactSourcesAndCacheAcrossRestart(bool replaceCollection, bool externalStorage)
    {
        await using var database = SqliteTestDatabase.Create($"SecRoot/{Guid.NewGuid():N}");
        await using var selected = SqliteTestDatabase.Create(nameof(SelectedSecPersistenceTests));
        var options = new DocumentTextStorageOptions { EnableExternalTextWrites = externalStorage };
        var reportRequests = 0;
        string? reportId = null;
        for (var restart = 0; restart < 2; restart++)
        {
            var builder = WebApplication.CreateBuilder();
            builder.Configuration["Research:DatabasePath"] = database.DatabasePath;
            builder.Configuration["SecSources:ContactUserAgent"] = "AlgoTrader/1.0 research@example.org";
            builder.Configuration["DocumentContent:EnableExternalTextWrites"] = externalStorage.ToString();
            if (replaceCollection)
            {
                builder.Services.AddKeyedSingleton<IDocumentCollectionStore>(PersistenceDomain.Equity,
                    new SqliteDocumentCollectionStore(selected.ConnectionString, options));
            }
            await HostServiceRegistration.RegisterAsync(builder);
            builder.Services.AddHttpClient("sec-sources").ConfigurePrimaryHttpMessageHandler(() => new SourceHttpResponseHandler(request =>
            {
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
                return new(HttpStatusCode.OK) { Content = new StringContent("<html><body><article><p>" + new string('a', 110000) + " RETAINED_SEC_REPORT</p></article></body></html>", System.Text.Encoding.UTF8, "text/html") };
            }));
            await using var app = builder.Build();
            await HostApplicationInitializer.InitializeAsync(app);

            var result = await app.Services.GetRequiredService<ISecReportImporter>().ImportAsync("0000320193", CancellationToken.None);

            Assert.That(result.Errors, Is.Empty);
            var report = result.Reports.Single();
            reportId ??= report.Id;
            Assert.That(report.Id, Is.EqualTo(reportId));
            var collection = app.Services.GetRequiredKeyedService<IDocumentCollectionStore>(PersistenceDomain.Equity);
            Assert.That((await collection.Ingestion.GetRunAsync(result.RunId, CancellationToken.None))!.Pending, Is.Zero);
            Assert.That(await collection.Content.ReadTextAsync(report.TextVersionId, CancellationToken.None), Does.EndWith("RETAINED_SEC_REPORT"));
            Assert.That((await collection.Content.GetDescriptorAsync(report.TextVersionId, CancellationToken.None)).StorageMode,
                Is.EqualTo(externalStorage ? "external" : "inline"));
            Assert.That(await app.Services.GetRequiredService<ICorporateReportReader>().ReadReportsAsync("sec:0000320193", DateTimeOffset.UtcNow, "HistoricalReconstruction", CancellationToken.None), Has.Length.EqualTo(1));
            var sources = app.Services.GetRequiredService<INativeSourceVersionReader>();
            Assert.That((await sources.GetFilingAsync(report.Id, CancellationToken.None)).Id, Is.EqualTo(report.Id));
            Assert.That((await sources.GetDocumentAsync(report.TextVersionId, CancellationToken.None)).Text, Does.EndWith("RETAINED_SEC_REPORT"));
        }
        Assert.That(reportRequests, Is.EqualTo(1));
    }

    private const string Submissions = """
        {"cik":"0000320193","filings":{"recent":{"accessionNumber":["0000320193-24-000123"],"form":["10-K"],"filingDate":["2024-11-01"],"primaryDocument":["report.htm"],"acceptanceDateTime":["2024-11-01T20:00:00Z"],"reportDate":["2024-09-30"]}}}
        """;
    private const string Facts = """
        {"cik":320193,"facts":{"us-gaap":{"Assets":{"units":{"USD":[{"val":1000,"end":"2024-09-30","accn":"0000320193-24-000123","filed":"2024-11-01"}]}}}}}
        """;
}
