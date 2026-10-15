using System.Globalization;
using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using AlgoTrader.Prediction;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HostV6;

public sealed class SqliteDocumentCollectionStore(string connection, DocumentTextStorageOptions? textStorageOptions = null,
    bool initializeNewsSources = true) : IDocumentCollectionStore
{
    public AlgoTrader.Persistence.IAnalysisInputVerifier InputVerifier { get; } = new SqliteAnalysisInputVerifier(connection);
    public ISecReportPersistence SecReports { get; } = new SqliteSecReportPersistence(connection, textStorageOptions);
    public IDocumentEvidenceReader Evidence { get; } = new SqliteDocumentEvidenceReader(connection);
    public IDocumentSourceReader Sources { get; } = new SqliteDocumentSourceReader(connection);
    public IDocumentContentReader Content { get; } = new VerifiedDocumentContentReader(connection, textStorageOptions?.Storage);
    public IDocumentManifestReader Manifests { get; } = new SqliteDocumentManifestReader(connection);
    public IDocumentIngestionStore Ingestion { get; } = new SqliteDocumentIngestionStore(connection);
    public IDocumentProvenanceStore Provenance { get; } = new SqliteDocumentProvenanceStore(connection);
    public IArchiveDocumentProjectionStore Projection { get; } = new ArchiveDocumentProjectionStore(connection, textStorageOptions);
    public IFedDocumentStore Fed { get; } = new SqliteFedDocumentStore(connection, textStorageOptions);
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS historical_documents (
              id TEXT PRIMARY KEY, provider TEXT NOT NULL, source_url TEXT NOT NULL,
              published_at TEXT NOT NULL, first_available_at TEXT NOT NULL,
              discovered_at TEXT NOT NULL, text TEXT NOT NULL, publisher TEXT NOT NULL,
              verified INTEGER NOT NULL DEFAULT 0);
            CREATE INDEX IF NOT EXISTS ix_historical_documents_available ON historical_documents(first_available_at);
            CREATE TABLE IF NOT EXISTS commoncrawl_captures (
              url TEXT NOT NULL, crawl TEXT NOT NULL, captured_at TEXT NOT NULL,
              digest TEXT NOT NULL, warc_file TEXT NOT NULL, offset INTEGER NOT NULL,
              length INTEGER NOT NULL, PRIMARY KEY(url,crawl,captured_at,digest));
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
        await SqliteDocumentSnapshotSchema.InitializeAsync(connection, cancellationToken);
        await HistoricalDocumentIntegritySchema.InitializeAsync(connection, cancellationToken);
        if (initializeNewsSources)
        {
            await new SqliteNewsSourceStore(connection).InitializeAsync(cancellationToken);
        }
    }
    public async Task<ResearchDocument[]> ReadDocumentsAsync(DateTimeOffset asOf, int limit, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        HistoricalDocumentResearchSql.RegisterTimestampFunctions(db);
        await using var command = db.CreateCommand();
        command.CommandText = HistoricalDocumentResearchSql.ReadHistoricalDocumentsWithKindSql;
        command.Parameters.AddWithValue("$asof", asOf.UtcTicks);
        command.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 10000));
        var list = new List<ResearchDocument>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(new(reader.GetString(0), reader.GetString(1), DateTimeOffset.Parse(reader.GetString(2), CultureInfo.InvariantCulture),
                DateTimeOffset.Parse(reader.GetString(3), CultureInfo.InvariantCulture), await new VerifiedDocumentContentReader(connection, textStorageOptions?.Storage).ReadTextAsync(reader.GetString(0), cancellationToken), reader.GetString(5), false,
                Kind: reader.GetString(6)));
        }
        return list.ToArray();
    }
    public async Task CompleteArchiveAsync(DocumentArchiveInput input, string status, string? reason, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(new SqliteConnectionStringBuilder(connection) { ForeignKeys = true }.ToString());
        await db.OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
        await SqliteDocumentIngestionStore.CompleteInTransactionAsync(db, transaction, input.ItemId, status, reason, cancellationToken);
        await SqliteDocumentProvenanceStore.CompleteInTransactionAsync(db, transaction,
            new(input.AttemptId, input.Capture.Id, DateTimeOffset.UtcNow, status == "quarantined" ? "failed" : "complete", reason), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
    public async Task SaveCrawlCaptureAsync(CrawlCapture capture, string rowItemId, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(new SqliteConnectionStringBuilder(connection) { ForeignKeys = true }.ToString());
        await db.OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT OR IGNORE INTO commoncrawl_captures VALUES($u,$c,$t,$d,$f,$o,$l)";
        command.Parameters.AddWithValue("$u", capture.Url);
        command.Parameters.AddWithValue("$c", capture.Crawl);
        command.Parameters.AddWithValue("$t", capture.CapturedAt.ToString("O"));
        command.Parameters.AddWithValue("$d", capture.Digest);
        command.Parameters.AddWithValue("$f", capture.WarcFile);
        command.Parameters.AddWithValue("$o", capture.Offset);
        command.Parameters.AddWithValue("$l", capture.Length);
        await command.ExecuteNonQueryAsync(cancellationToken);
        await SqliteDocumentIngestionStore.CompleteInTransactionAsync(db, transaction, rowItemId, "accepted", null, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
    public async Task<CrawlCapture[]> ReadCrawlCapturesAsync(int limit, CancellationToken cancellationToken)
    {
        var captures = new List<CrawlCapture>();
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT url,captured_at,crawl,digest,warc_file,offset,length FROM commoncrawl_captures ORDER BY captured_at LIMIT $n";
        command.Parameters.AddWithValue("$n", limit);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            captures.Add(new(reader.GetString(0), DateTimeOffset.Parse(reader.GetString(1)), reader.GetString(2),
                reader.GetString(3), reader.GetString(4), reader.GetInt64(5), reader.GetInt64(6)));
        }
        return captures.ToArray();
    }
}
