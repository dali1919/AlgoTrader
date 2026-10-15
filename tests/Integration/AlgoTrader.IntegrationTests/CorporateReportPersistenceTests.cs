using System.Text;
using AlgoTrader.Domain;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.IntegrationTests;

public sealed class CorporateReportPersistenceTests
{
    [Test]
    public async Task SaveAsync_OfficialFilingAndFacts_PreservesUnitsReplayAndBothTemporalModes()
    {
        await using var database = SqliteTestDatabase.Create(nameof(CorporateReportPersistenceTests));
        using var http = new HttpClient();
        await new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance).InitializeAsync(CancellationToken.None);
        var observed = DateTimeOffset.UtcNow.AddMinutes(1);
        var published = new DateTimeOffset(2024, 11, 1, 20, 0, 0, TimeSpan.Zero);
        const string accession = "0000320193-24-000123";
        const string text = "Annual financial report with complete Assets statement.";
        const string factsJson = """
            {"cik":320193,"facts":{"us-gaap":{"Assets":{"units":{"USD":[{"val":1000,"end":"2024-09-30","accn":"0000320193-24-000123","filed":"2024-11-01"}]}}}}}
            """;
        var provenance = new SqliteDocumentProvenanceStore(database.ConnectionString);
        const string url = "https://www.sec.gov/Archives/edgar/data/320193/000032019324000123/report.htm";
        var attempt = await provenance.BeginAttemptAsync(url, "sec-full-v1", published, CancellationToken.None);
        await provenance.SaveCaptureAsync(new("report-capture", url, url, published, 200, "text/html", null, null, Encoding.UTF8.GetBytes(text), true, null), CancellationToken.None);
        await provenance.SaveCaptureAsync(new("facts-capture", "https://data.sec.gov/api/xbrl/companyfacts/CIK0000320193.json",
            "https://data.sec.gov/api/xbrl/companyfacts/CIK0000320193.json", observed, 200, "application/json", null, null, Encoding.UTF8.GetBytes(factsJson), true, null), CancellationToken.None);
        const string submissionsJson = """
            {"cik":"0000320193","filings":{"recent":{"accessionNumber":["0000320193-24-000123"],"form":["10-K"],"filingDate":["2024-11-01"],"primaryDocument":["report.htm"],"acceptanceDateTime":["2024-11-01T20:00:00Z"],"reportDate":["2024-09-30"]}}}
            """;
        const string submissionsUrl = "https://data.sec.gov/submissions/CIK0000320193.json";
        await provenance.SaveCaptureAsync(new("submissions-capture", submissionsUrl, submissionsUrl, observed, 200,
            "application/json", null, null, Encoding.UTF8.GetBytes(submissionsJson), true, null), CancellationToken.None);
        await using var db = await database.OpenConnectionAsync();
        await using (var transaction = (Microsoft.Data.Sqlite.SqliteTransaction)await db.BeginTransactionAsync())
        {
            await using var seed = db.CreateCommand();
            seed.Transaction = transaction;
            seed.CommandText = "INSERT INTO historical_documents(id,provider,source_url,published_at,first_available_at,discovered_at,text,publisher) VALUES('report','SEC',$url,$at,$at,$at,$text,'SEC')";
            seed.Parameters.AddWithValue("$url", url); seed.Parameters.AddWithValue("$at", published.ToString("O")); seed.Parameters.AddWithValue("$text", text);
            await seed.ExecuteNonQueryAsync();
            await DocumentVersionWriter.AppendAsync(db, transaction, "report", url, published, published, text, "financial-report", "complete", "sec-full-v1",
                "report-capture", attempt, "official-filing-reconstruction", "sec-acceptance", "report-capture", CancellationToken.None,
                extractionManifest: new("html", true, null, null, 0, 0, false, new string('A', 64), []));
            await transaction.CommitAsync();
        }
        var store = new SqliteCorporateReportStore(database.ConnectionString, new EvidenceTestClock(observed));
        await store.InitializeAsync(CancellationToken.None);
        var source = new CorporateReportSource("filing-v1", "sec:0000320193", accession, "10-K", published, observed, "report:extraction:1", "complete",
            "facts-capture", SecCompanyFactsParser.Parse(factsJson, "0000320193", accession), "submissions-capture");

        await store.SaveAsync(source, CancellationToken.None);
        await store.SaveAsync(source, CancellationToken.None);
        var reports = await store.ReadReportsAsync(source.IssuerId, observed, "StrictObservedAsOf", CancellationToken.None);

        Assert.That(reports, Has.Length.EqualTo(1));
        var exact = await new SqliteNativeSourceVersionReader(database.ConnectionString).GetFilingAsync(source.Id, CancellationToken.None);
        Assert.That(exact.Accession, Is.EqualTo(source.Accession));
        Assert.That(exact.Facts.Single().Value, Is.EqualTo(1000));
        Assert.ThrowsAsync<KeyNotFoundException>(() => new SqliteNativeSourceVersionReader(database.ConnectionString).GetFilingAsync("missing", CancellationToken.None));
        var snapshots = new SqliteInputSnapshotStore(database.ConnectionString);
        await snapshots.InitializeAsync(CancellationToken.None);
        var reference = new AnalysisDataReference("filing", reports[0].Id, ContentFingerprint.ComputeSha256Hex(System.Text.Json.JsonSerializer.Serialize(reports[0])), published);
        var context = new AnalysisContext("filing-input", observed, 5, "days", "StrictObservedAsOf", "native-source-v1", [source.IssuerId], [reference], "test-v1", new string('A', 64));
        Assert.That((await snapshots.FreezeAsync(context, CancellationToken.None)).Context.Inputs.Single(), Is.EqualTo(reference));
        Assert.ThrowsAsync<ArgumentException>(() => snapshots.FreezeAsync(context with { RequestKey = "wrong-filing-scope", Scope = ["sec:0000000001"] }, CancellationToken.None));
        Assert.That(reports[0].Facts.Single().Unit, Is.EqualTo("USD"));
        Assert.That(reports[0].Facts.Single().Value, Is.EqualTo(1000));
        Assert.That(await store.ReadReportsAsync(source.IssuerId, observed.AddTicks(-1), "StrictObservedAsOf", CancellationToken.None), Is.Empty);
        Assert.That(await store.ReadReportsAsync(source.IssuerId, published, "HistoricalReconstruction", CancellationToken.None), Has.Length.EqualTo(1));
        Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(source with { Form = "10-Q" }, CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(source with { Id = "wrong-issuer", IssuerId = "sec:0000000001" }, CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => store.ReadReportsAsync(source.IssuerId, observed, "unknown", CancellationToken.None));
    }
}
