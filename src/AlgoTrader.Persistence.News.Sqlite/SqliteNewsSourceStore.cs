using System.Text.Json;
using AlgoTrader.Application.Ports;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteNewsSourceStore(string connectionString, TimeProvider? clock = null) : AlgoTrader.Persistence.News.INewsSourceStore
{
    public Task InitializeAsync(CancellationToken cancellationToken) =>
        SqliteDataModelMigration.ApplyAsync(connectionString, "news-sources", 1, NewsSourceSql.Schema, cancellationToken);

    public async Task SaveGdeltAsync(string rawLine, string captureId, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(new SqliteConnectionStringBuilder(connectionString) { ForeignKeys = true }.ToString());
        await db.OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
        await WriteGdeltAsync(db, transaction, rawLine, captureId, cancellationToken, (clock ?? TimeProvider.System).GetUtcNow());
        await transaction.CommitAsync(cancellationToken);
    }

    public static async Task WriteGdeltAsync(SqliteConnection db, SqliteTransaction transaction, string rawLine,
        string captureId, CancellationToken cancellationToken, DateTimeOffset? recordedAtUtc = null)
    {
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT captured_ticks FROM document_fetch_captures WHERE id=$capture AND json_extract(metadata_json,'$.RawComplete')=1 AND json_extract(metadata_json,'$.Error') IS NULL";
        command.Parameters.AddWithValue("$capture", captureId);
        var captured = await command.ExecuteScalarAsync(cancellationToken);
        if (captured is null)
        {
            throw new ArgumentException("GDELT event requires a complete retained archive capture.");
        }
        var source = GdeltDailyEventParser.Parse(rawLine, captureId, new DateTimeOffset(Convert.ToInt64(captured), TimeSpan.Zero));
        source = source with
        {
            RecordedAtUtc = (recordedAtUtc ?? DateTimeOffset.UtcNow).ToUniversalTime()
        };
        if (source.CapturedAtUtc > source.RecordedAtUtc)
        {
            throw new ArgumentException("GDELT capture cannot occur after its local observation.");
        }
        var json = JsonSerializer.Serialize(source);
        command.CommandText = "INSERT INTO news_event_versions VALUES($id,$event,$capture,$available,$observed,$json,$hash) ON CONFLICT(id) DO NOTHING";
        command.Parameters.AddWithValue("$id", source.VersionId);
        command.Parameters.AddWithValue("$event", source.GlobalEventId);
        command.Parameters.AddWithValue("$available", source.AvailableAtUtc.UtcTicks);
        command.Parameters.AddWithValue("$observed", source.RecordedAtUtc.UtcTicks);
        command.Parameters.AddWithValue("$json", json);
        command.Parameters.AddWithValue("$hash", ContentFingerprint.ComputeSha256Hex(json));
        await command.ExecuteNonQueryAsync(cancellationToken);
        var article = ContentFingerprint.ComputeSha256Hex(source.ArticleUrl);
        command.CommandText = "INSERT INTO news_article_refs VALUES($article,$url) ON CONFLICT(id) DO NOTHING; INSERT INTO news_event_article_links VALUES($id,$article) ON CONFLICT DO NOTHING";
        command.Parameters.AddWithValue("$article", article);
        command.Parameters.AddWithValue("$url", source.ArticleUrl);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<NativeNewsEvent[]> ReadEventsAsync(DateTimeOffset asOfUtc, string temporalMode, int limit, CancellationToken cancellationToken)
    {
        if (temporalMode is not ("HistoricalReconstruction" or "StrictObservedAsOf") || limit is < 1 or > 10000)
        {
            throw new ArgumentException("Invalid news source window.");
        }
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT payload_json,content_hash FROM news_event_versions WHERE available_ticks<=$asof AND ($strict=0 OR observed_ticks<=$asof) ORDER BY available_ticks,id LIMIT $limit";
        command.Parameters.AddWithValue("$asof", asOfUtc.UtcTicks);
        command.Parameters.AddWithValue("$strict", temporalMode == "StrictObservedAsOf" ? 1 : 0);
        command.Parameters.AddWithValue("$limit", limit);
        var sources = new List<NativeNewsEvent>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var json = reader.GetString(0);
            if (ContentFingerprint.ComputeSha256Hex(json) != reader.GetString(1))
            {
                throw new InvalidDataException("Native news source checksum mismatch.");
            }
            sources.Add(JsonSerializer.Deserialize<NativeNewsEvent>(json) ?? throw new InvalidDataException("Native news source is absent."));
        }
        return sources.ToArray();
    }
}
