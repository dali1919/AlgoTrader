using System.Net;
using System.Text;
using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;

namespace AlgoTrader.IntegrationTests;

public sealed class SecRevisionRecoveryAcceptanceTests
{
    private const string Cik = "0000320193";
    private const string OriginalAccession = "0000320193-24-000123";
    private const string AmendmentAccession = "0000320193-24-000124";
    private static readonly SecSourceOptions Options = new() { ContactUserAgent = "AlgoTrader/1.0 research@example.org", MaximumReports = 3 };

    [TestCase("10-K")]
    [TestCase("20-F")]
    [TestCase("40-F")]
    public async Task ImportAsync_AnnualReportThenAmendment_PreservesExactSourcesAndLocalObservationBoundary(string form)
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create(nameof(SecRevisionRecoveryAcceptanceTests));
        var amendment = false;
        using var http = Client(form, () => amendment);
        var persistence = new SqliteSecReportPersistence(database.ConnectionString);
        await persistence.InitializeAsync(CancellationToken.None);
        var first = await new SecCorporateReportImporter(http, persistence, Options).ImportAsync(Cik, CancellationToken.None);
        Assert.That(first.Errors, Is.Empty);
        var original = first.Reports.Single();
        var beforeAmendment = DateTimeOffset.UtcNow;

        // Act
        amendment = true;
        var importer = new SecCorporateReportImporter(http, new SqliteSecReportPersistence(database.ConnectionString), Options);
        var second = await importer.ImportAsync(Cik, CancellationToken.None);
        var replay = await importer.ImportAsync(Cik, CancellationToken.None);
        var oldCutoff = await persistence.ReadReportsAsync("sec:" + Cik, beforeAmendment, "StrictObservedAsOf", CancellationToken.None);
        var reconstructed = await persistence.ReadReportsAsync("sec:" + Cik, new(2024, 12, 1, 0, 0, 0, TimeSpan.Zero), "HistoricalReconstruction", CancellationToken.None);

        // Assert
        Assert.That(second.Errors, Is.Empty);
        Assert.That(second.Reports.Select(row => row.Form), Is.EquivalentTo(new[] { form, form + "/A" }));
        Assert.That(second.Reports.Single(row => row.Accession == OriginalAccession).Id, Is.EqualTo(original.Id));
        Assert.That(oldCutoff.Select(row => row.Id), Is.EqualTo(new[] { original.Id }));
        Assert.That(reconstructed, Has.Length.EqualTo(2));
        Assert.That(replay.Reports.Select(row => row.Id), Is.EquivalentTo(second.Reports.Select(row => row.Id)));
        var corrected = second.Reports.Single(row => row.Accession == AmendmentAccession);
        Assert.That(corrected.Facts.Single().Value, Is.EqualTo(1200));
        Assert.That(corrected.Facts.Single().Taxonomy, Is.EqualTo(form == "20-F" ? "ifrs-full" : "us-gaap"));
        Assert.That(await persistence.Content.ReadTextAsync(corrected.TextVersionId, CancellationToken.None), Does.Contain("AMENDED_REPORT_END"));
        Assert.That(await persistence.Content.ReadTextAsync(original.TextVersionId, CancellationToken.None), Does.Contain("ORIGINAL_REPORT_END"));
        Assert.That(await ScalarAsync(database, "SELECT COUNT(*) FROM equity_filing_versions"), Is.EqualTo(2));
        Assert.That(await ScalarAsync(database, "SELECT COUNT(*) FROM document_extraction_versions"), Is.EqualTo(2));
        Assert.That((await persistence.Ingestion.GetRunAsync(replay.RunId, CancellationToken.None))!.Pending, Is.Zero);
    }

    [TestCase("document_extraction_versions")]
    [TestCase("equity_filing_versions")]
    public async Task ImportAsync_StorageFailsBetweenStages_RecordsFailureAndRepairsOnRestart(string failingTable)
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create(nameof(SecRevisionRecoveryAcceptanceTests));
        using var http = Client("10-K", () => false);
        var persistence = new SqliteSecReportPersistence(database.ConnectionString);
        await persistence.InitializeAsync(CancellationToken.None);
        await ExecuteAsync(database, "CREATE TRIGGER injected_stop BEFORE INSERT ON " + failingTable + " BEGIN SELECT RAISE(ABORT,'injected-stop'); END");

        // Act
        var interrupted = await new SecCorporateReportImporter(http, persistence, Options).ImportAsync(Cik, CancellationToken.None);
        var failedRun = (await persistence.Ingestion.GetRunAsync(interrupted.RunId, CancellationToken.None))!;

        // Assert
        Assert.That(interrupted.Reports, Is.Empty);
        Assert.That(interrupted.Errors, Has.Length.EqualTo(1));
        Assert.That(failedRun.Pending, Is.Zero, "A handled storage failure must not leave a finished run pending");
        Assert.That(failedRun.Quarantined, Is.EqualTo(1), "The rejected persistence stage needs a durable reason");
        await ExecuteAsync(database, "DROP TRIGGER injected_stop");
        var restarted = new SecCorporateReportImporter(http, new SqliteSecReportPersistence(database.ConnectionString), Options);
        Assert.That((await restarted.ImportAsync(Cik, CancellationToken.None)).Errors, Is.Empty);
        Assert.That((await restarted.ImportAsync(Cik, CancellationToken.None)).Errors, Is.Empty);
        Assert.That(await ScalarAsync(database, "SELECT COUNT(*) FROM equity_filing_versions"), Is.EqualTo(1));
        Assert.That(await ScalarAsync(database, "SELECT COUNT(*) FROM document_extraction_versions"), Is.EqualTo(1));
        Assert.That(await ScalarAsync(database, "PRAGMA integrity_check"), Is.EqualTo("ok"));
    }

    private static HttpClient Client(string form, Func<bool> hasAmendment) => new(new SourceHttpResponseHandler(request =>
    {
        var amended = hasAmendment();
        var accessions = amended ? new[] { OriginalAccession, AmendmentAccession } : [OriginalAccession];
        var dates = amended ? new[] { "2024-11-01", "2024-11-02" } : ["2024-11-01"];
        var url = request.RequestUri!.AbsoluteUri;
        if (url.Contains("submissions/", StringComparison.Ordinal))
        {
            return JsonResponse(new
            {
                cik = Cik,
                filings = new
                {
                    recent = new
                    {
                        accessionNumber = accessions,
                        form = amended ? new[] { form, form + "/A" } : [form],
                        filingDate = dates,
                        primaryDocument = amended ? new[] { "original.htm", "amended.htm" } : ["original.htm"],
                        acceptanceDateTime = dates.Select(date => date + "T20:00:00Z").ToArray(),
                        reportDate = accessions.Select(_ => "2024-09-30").ToArray()
                    }
                }
            });
        }
        if (url.Contains("companyfacts/", StringComparison.Ordinal))
        {
            return JsonResponse(new
            {
                cik = 320193,
                facts = new Dictionary<string, object>
                {
                    [form == "20-F" ? "ifrs-full" : "us-gaap"] = new
                    {
                        Assets = new { units = new { USD = accessions.Select((accession, i) => new { val = i == 0 ? 1000 : 1200, end = "2024-09-30", accn = accession, filed = dates[i] }).ToArray() } }
                    }
                }
            });
        }
        return new(HttpStatusCode.OK)
        {
            Content = new StringContent("<article><p>Annual financial statements " + (url.EndsWith("amended.htm", StringComparison.Ordinal) ? "AMENDED_REPORT_END" : "ORIGINAL_REPORT_END") + "</p></article>", Encoding.UTF8, "text/html")
        };
    }));

    private static HttpResponseMessage JsonResponse(object value) => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };

    private static async Task<object?> ScalarAsync(SqliteTestDatabase database, string sql)
    {
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }

    private static async Task ExecuteAsync(SqliteTestDatabase database, string sql)
    {
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}
