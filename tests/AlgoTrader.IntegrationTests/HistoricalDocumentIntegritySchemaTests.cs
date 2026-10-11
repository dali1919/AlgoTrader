using System.Net;
using AlgoTrader.HostV6;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class HistoricalDocumentIntegritySchemaTests
{
    [Test]
    public async Task InitializeAsync_AddsIntegrityMetadataWithoutChangingLegacyRows()
    {
        var databasePath = Path.Combine(
            Path.GetTempPath(),
            $"historical-documents-{Guid.NewGuid():N}.db");
        var connection = $"Data Source={databasePath};Foreign Keys=True";

        try
        {
            using var http = new HttpClient(new StubHandler());
            var adapters = new HistoricalDocumentAdapters(
                http,
                connection,
                NullLogger<HistoricalDocumentAdapters>.Instance);
            await adapters.InitializeAsync(CancellationToken.None);

            await using (var db = new SqliteConnection(connection))
            {
                await db.OpenAsync();
                await using var insert = db.CreateCommand();
                insert.CommandText = """
                    INSERT INTO historical_documents(
                        id, provider, source_url, published_at, first_available_at,
                        discovered_at, text, publisher, verified)
                    VALUES(
                        'legacy-fed', 'fed-rss', 'https://www.federalreserve.gov/legacy.htm',
                        '2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z',
                        '2026-01-01T00:00:00Z', 'Legacy content', 'Federal Reserve', 0);
                    """;
                await insert.ExecuteNonQueryAsync();
            }

            await HistoricalDocumentIntegritySchema.InitializeAsync(
                connection,
                CancellationToken.None);
            await HistoricalDocumentIntegritySchema.InitializeAsync(
                connection,
                CancellationToken.None);

            await using (var db = new SqliteConnection(connection))
            {
                await db.OpenAsync();

                await using var verify = db.CreateCommand();
                verify.CommandText = """
                    SELECT verified, extraction_status, document_type
                    FROM historical_documents
                    WHERE id = 'legacy-fed';
                    """;
                await using var reader = await verify.ExecuteReaderAsync();
                Assert.That(await reader.ReadAsync(), Is.True);
                Assert.That(reader.GetInt32(0), Is.Zero);
                Assert.That(reader.GetString(1), Is.EqualTo("legacy"));
                Assert.That(reader.GetString(2), Is.EqualTo("unknown"));
                await reader.CloseAsync();

                await using var versions = db.CreateCommand();
                versions.CommandText = """
                    SELECT COUNT(*) FROM sqlite_master
                    WHERE type = 'table' AND name IN (
                        'historical_document_versions',
                        'historical_document_assets',
                        'historical_document_ingestion_errors');
                    """;
                Assert.That(Convert.ToInt32(await versions.ExecuteScalarAsync()), Is.EqualTo(3));

                await using var duplicate = db.CreateCommand();
                duplicate.CommandText = """
                    INSERT INTO historical_documents(
                        id, provider, source_url, published_at, first_available_at,
                        discovered_at, text, publisher, verified)
                    VALUES(
                        'duplicate-fed', 'fed-rss', 'https://www.federalreserve.gov/legacy.htm',
                        '2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z',
                        '2026-01-01T00:00:00Z', 'Duplicate content', 'Federal Reserve', 0);
                    """;
                Assert.ThrowsAsync<SqliteException>(async () =>
                {
                    await duplicate.ExecuteNonQueryAsync();
                });
            }
        }
        finally
        {
            if (File.Exists(databasePath))
            {
                File.Delete(databasePath);
            }
        }
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<rss/>", System.Text.Encoding.UTF8, "application/xml")
            });
        }
    }
}
