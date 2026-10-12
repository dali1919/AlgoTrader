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

    [Test]
    public async Task InitializeAsync_MergesFragmentDuplicatesAndPreservesRelations()
    {
        var databasePath = Path.Combine(
            Path.GetTempPath(),
            $"historical-document-fragments-{Guid.NewGuid():N}.db");
        var connection = $"Data Source={databasePath};Foreign Keys=True";
        const string canonicalUrl = "https://www.federalreserve.gov/monetarypolicy/minutes.htm";
        const string childUrl = "https://www.federalreserve.gov/monetarypolicy/appendix.htm";
        const string canonicalAsset = "https://www.federalreserve.gov/monetarypolicy/files/table.pdf";

        try
        {
            using var http = new HttpClient(new StubHandler());
            var adapters = new HistoricalDocumentAdapters(
                http,
                connection,
                NullLogger<HistoricalDocumentAdapters>.Instance);
            await adapters.InitializeAsync(CancellationToken.None);
            await HistoricalDocumentIntegritySchema.InitializeAsync(connection, CancellationToken.None);

            await using (var db = new SqliteConnection(connection))
            {
                await db.OpenAsync();
                await using var seed = db.CreateCommand();
                seed.CommandText = """
                    INSERT INTO historical_documents(
                        id, provider, source_url, published_at, first_available_at,
                        discovered_at, text, publisher, verified, content_hash,
                        extraction_status, document_type, extractor_version, retrieved_at,
                        parent_document_id)
                    VALUES
                        ('doc-base', 'fed-rss', $url, '2020-02-19T00:00:00Z',
                         '2020-02-19T00:00:00Z', '2026-10-12T00:00:00Z', 'Canonical text',
                         'Federal Reserve', 0, 'base-hash', 'complete', 'minutes',
                         'fed-rss-v3', '2026-10-12T00:00:00Z', NULL),
                        ('doc-fragment', 'fed-rss', $url || '#mainNav', '2020-02-19T00:00:00Z',
                         '2026-10-12T00:00:00Z', '2026-10-12T00:00:00Z', 'Duplicate text',
                         'Federal Reserve', 0, 'fragment-hash', 'complete', 'minutes',
                         'fed-rss-v3', '2026-10-12T00:00:00Z', NULL),
                        ('child-doc', 'fed-rss', $child, '2020-02-19T00:00:00Z',
                         '2026-10-12T00:00:00Z', '2026-10-12T00:00:00Z', 'Appendix',
                         'Federal Reserve', 0, 'child-hash', 'complete', 'minutes',
                         'fed-rss-v3', '2026-10-12T00:00:00Z', 'doc-fragment');

                    INSERT INTO historical_document_versions(
                        document_id, content_hash, captured_at, extractor_version,
                        extraction_status, text)
                    VALUES
                        ('doc-base', 'base-hash', '2026-10-12T00:00:00Z',
                         'fed-rss-v3', 'complete', 'Canonical text'),
                        ('doc-fragment', 'fragment-hash', '2026-10-12T00:00:00Z',
                         'fed-rss-v3', 'complete', 'Duplicate text');

                    INSERT INTO historical_document_assets(
                        id, parent_document_id, asset_url, asset_label, asset_type,
                        extraction_status, content_hash, discovered_at, retrieved_at)
                    VALUES
                        ('asset-canonical', 'doc-base', $asset, 'Table', 'minutes',
                         'complete', 'asset-hash', '2026-10-12T00:00:00Z', '2026-10-12T00:00:00Z'),
                        ('asset-fragment', 'doc-fragment', $asset || '#mainNav', 'Table', 'minutes',
                         'complete', 'asset-hash', '2026-10-12T00:00:00Z', '2026-10-12T00:00:00Z'),
                        ('asset-fragment-unique', 'doc-fragment', 'https://www.federalreserve.gov/monetarypolicy/files/extra.pdf#content',
                         'Extra', 'minutes', 'complete', 'extra-hash',
                         '2026-10-12T00:00:00Z', '2026-10-12T00:00:00Z');

                    INSERT INTO historical_document_ingestion_errors(
                        id, provider, source_url, stage, error_type, error_message, occurred_at)
                    VALUES('fragment-error', 'fed-rss', $url || '#mainNav',
                           'fetch-page', 'Http302', 'Redirect', '2026-10-12T00:00:00Z');
                    """;
                seed.Parameters.AddWithValue("$url", canonicalUrl);
                seed.Parameters.AddWithValue("$child", childUrl);
                seed.Parameters.AddWithValue("$asset", canonicalAsset);
                await seed.ExecuteNonQueryAsync();
            }

            await using (var verifySeed = new SqliteConnection(connection))
            {
                await verifySeed.OpenAsync();
                await using var assetsSeeded = verifySeed.CreateCommand();
                assetsSeeded.CommandText = """
                    SELECT COUNT(*) FROM historical_document_assets
                    WHERE parent_document_id = 'doc-fragment';
                    """;
                Assert.That(Convert.ToInt32(await assetsSeeded.ExecuteScalarAsync()), Is.EqualTo(2),
                    "Both fragment assets must be present before running the migration.");
            }

            await HistoricalDocumentIntegritySchema.InitializeAsync(connection, CancellationToken.None);

            await using (var db = new SqliteConnection(connection))
            {
                await db.OpenAsync();

                await using var documents = db.CreateCommand();
                documents.CommandText = """
                    SELECT COUNT(*) FROM historical_documents
                    WHERE provider = 'fed-rss'
                      AND source_url IN ($url, $url || '#mainNav');
                    """;
                documents.Parameters.AddWithValue("$url", canonicalUrl);
                Assert.That(Convert.ToInt32(await documents.ExecuteScalarAsync()), Is.EqualTo(1));

                await using var versions = db.CreateCommand();
                versions.CommandText = """
                    SELECT COUNT(*) FROM historical_document_versions
                    WHERE document_id = 'doc-base';
                    """;
                Assert.That(Convert.ToInt32(await versions.ExecuteScalarAsync()), Is.EqualTo(2));

                await using var child = db.CreateCommand();
                child.CommandText = """
                    SELECT parent_document_id FROM historical_documents WHERE id = 'child-doc';
                    """;
                Assert.That(await child.ExecuteScalarAsync(), Is.EqualTo("doc-base"));

                await using var assets = db.CreateCommand();
                assets.CommandText = """
                    SELECT COUNT(*) FROM historical_document_assets
                    WHERE parent_document_id = 'doc-base'
                      AND asset_url = $url;
                    """;
                assets.Parameters.AddWithValue("$url", canonicalAsset);
                Assert.That(Convert.ToInt32(await assets.ExecuteScalarAsync()), Is.EqualTo(1));

                await using var uniqueAsset = db.CreateCommand();
                uniqueAsset.CommandText = """
                    SELECT COUNT(*) FROM historical_document_assets
                    WHERE parent_document_id = 'doc-base'
                      AND asset_url = 'https://www.federalreserve.gov/monetarypolicy/files/extra.pdf';
                    """;
                uniqueAsset.Parameters.AddWithValue("$url", canonicalAsset);
                var extraAssetCount = Convert.ToInt32(await uniqueAsset.ExecuteScalarAsync());
                await using var assetDiagnostics = db.CreateCommand();
                assetDiagnostics.CommandText = """
                    SELECT group_concat(parent_document_id || '|' || asset_url || '|' || id, ';')
                    FROM historical_document_assets;
                    """;
                var actualAssets = await assetDiagnostics.ExecuteScalarAsync() as string ?? "(none)";
                Assert.That(extraAssetCount, Is.EqualTo(1),
                    $"Unique fragment asset should be retained and canonicalized after migration. Actual assets: {actualAssets}");

                await using var errors = db.CreateCommand();
                errors.CommandText = """
                    SELECT COUNT(*) FROM historical_document_ingestion_errors
                    WHERE source_url = $url || '#mainNav';
                    """;
                errors.Parameters.AddWithValue("$url", canonicalUrl);
                Assert.That(Convert.ToInt32(await errors.ExecuteScalarAsync()), Is.Zero);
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
