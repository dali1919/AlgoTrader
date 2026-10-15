using System.Globalization;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HostV6;

public sealed class SqliteArchiveProgressStore(string connection) : IArchiveProgressStore
{
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS archive_progress (
                key TEXT PRIMARY KEY, capture_id TEXT, next_row INTEGER NOT NULL DEFAULT 0,
                rejected INTEGER NOT NULL DEFAULT 0, complete INTEGER NOT NULL DEFAULT 0,
                lease TEXT, lease_until INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS crawl_extraction_work (
                url TEXT NOT NULL, crawl TEXT NOT NULL, captured_at TEXT NOT NULL, digest TEXT NOT NULL,
                profile TEXT NOT NULL, attempts INTEGER NOT NULL DEFAULT 0, complete INTEGER NOT NULL DEFAULT 0,
                lease TEXT, lease_until INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY(url,crawl,captured_at,digest,profile));
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<ArchiveWork?> ClaimAsync(string key, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        var lease = Guid.NewGuid().ToString("N");
        command.CommandText = """
            INSERT INTO archive_progress(key,lease,lease_until) VALUES($key,$lease,$until)
            ON CONFLICT(key) DO UPDATE SET lease=$lease,lease_until=$until
            WHERE archive_progress.lease IS NULL OR archive_progress.lease_until <= $now
            RETURNING capture_id,next_row,rejected,complete;
            """;
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$lease", lease);
        AddLeaseTimes(command);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new(key, lease, reader.IsDBNull(0) ? null : reader.GetString(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetBoolean(3))
            : null;
    }

    public async Task<ArchiveWork> AttachCaptureAsync(ArchiveWork work, string captureId, bool reset, CancellationToken cancellationToken)
    {
        var updated = work with
        {
            CaptureId = captureId,
            NextRow = reset ? 0 : work.NextRow,
            Rejected = reset ? 0 : work.Rejected,
            Complete = !reset && work.Complete
        };
        await SaveAsync(updated, cancellationToken);
        return updated;
    }

    public async Task<ArchiveWork> AdvanceAsync(ArchiveWork work, int nextRow, int rejected, bool complete, CancellationToken cancellationToken)
    {
        if (nextRow < work.NextRow || rejected < work.Rejected)
        {
            throw new ArgumentException("Archive progress cannot move backwards");
        }
        var updated = work with
        {
            NextRow = nextRow,
            Rejected = rejected,
            Complete = complete
        };
        await SaveAsync(updated, cancellationToken);
        return updated;
    }

    private async Task SaveAsync(ArchiveWork work, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = """
            UPDATE archive_progress SET capture_id=$capture,next_row=$row,rejected=$rejected,complete=$complete,lease_until=$until
            WHERE key=$key AND lease=$lease AND lease_until>$now;
            """;
        command.Parameters.AddWithValue("$key", work.Key);
        command.Parameters.AddWithValue("$lease", work.Lease);
        command.Parameters.AddWithValue("$capture", (object?)work.CaptureId ?? DBNull.Value);
        command.Parameters.AddWithValue("$row", work.NextRow);
        command.Parameters.AddWithValue("$rejected", work.Rejected);
        command.Parameters.AddWithValue("$complete", work.Complete);
        AddLeaseTimes(command);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
        {
            throw new InvalidOperationException("Archive lease expired or was replaced");
        }
    }

    public async Task ReleaseAsync(ArchiveWork work, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "UPDATE archive_progress SET lease=NULL,lease_until=0 WHERE key=$key AND lease=$lease";
        command.Parameters.AddWithValue("$key", work.Key);
        command.Parameters.AddWithValue("$lease", work.Lease);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<CrawlCapture?> ClaimCaptureAsync(string profile, string lease, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        // Serializing selection and claim prevents separate workers from downloading the same range.
        await using var transaction = db.BeginTransaction(deferred: false);
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$profile", profile);
        command.CommandText = """
            SELECT c.url,c.captured_at,c.crawl,c.digest,c.warc_file,c.offset,c.length
            FROM commoncrawl_captures c LEFT JOIN crawl_extraction_work w
            ON c.url=w.url AND c.crawl=w.crawl AND c.captured_at=w.captured_at AND c.digest=w.digest AND w.profile=$profile
            WHERE COALESCE(w.complete,0)=0 AND COALESCE(w.attempts,0)<3
                AND (w.lease IS NULL OR w.lease_until <= $now)
            ORDER BY COALESCE(w.attempts,0),c.captured_at,c.url,c.crawl,c.digest LIMIT 1;
            """;
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.UtcTicks);
        CrawlCapture? capture;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            capture = await reader.ReadAsync(cancellationToken)
                ? new(reader.GetString(0), DateTimeOffset.Parse(reader.GetString(1), CultureInfo.InvariantCulture), reader.GetString(2),
                    reader.GetString(3), reader.GetString(4), reader.GetInt64(5), reader.GetInt64(6))
                : null;
        }
        if (capture is not null)
        {
            command.CommandText = """
                INSERT INTO crawl_extraction_work(url,crawl,captured_at,digest,profile,attempts,lease,lease_until)
                VALUES($url,$crawl,$at,$digest,$profile,1,$lease,$until)
                ON CONFLICT(url,crawl,captured_at,digest,profile)
                DO UPDATE SET lease=$lease,lease_until=$until,attempts=crawl_extraction_work.attempts+1;
                """;
            AddCapture(command, capture);
            command.Parameters.AddWithValue("$lease", lease);
            command.Parameters.AddWithValue("$until", DateTimeOffset.UtcNow.AddMinutes(30).UtcTicks);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return capture;
    }

    public async Task CompleteCaptureAsync(CrawlCapture capture, string profile, string lease, bool success, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = """
            UPDATE crawl_extraction_work SET complete=MAX(complete,$complete),lease=CASE WHEN $complete THEN NULL ELSE lease END,lease_until=$until
            WHERE url=$url AND crawl=$crawl AND captured_at=$at AND digest=$digest AND profile=$profile AND lease=$lease;
            """;
        AddCapture(command, capture);
        command.Parameters.AddWithValue("$profile", profile);
        command.Parameters.AddWithValue("$lease", lease);
        command.Parameters.AddWithValue("$complete", success);
        command.Parameters.AddWithValue("$until", DateTimeOffset.UtcNow.AddMinutes(1).UtcTicks);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
        {
            throw new InvalidOperationException("Capture lease was replaced");
        }
    }

    public async Task<int> CountUnfinishedCapturesAsync(string profile, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*) FROM commoncrawl_captures c LEFT JOIN crawl_extraction_work w
            ON c.url=w.url AND c.crawl=w.crawl AND c.captured_at=w.captured_at AND c.digest=w.digest AND w.profile=$profile
            WHERE COALESCE(w.complete,0)=0;
            """;
        command.Parameters.AddWithValue("$profile", profile);
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    public async Task AcknowledgeCaptureAsync(CrawlCapture capture, string profile, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO crawl_extraction_work(url,crawl,captured_at,digest,profile,complete)
            VALUES($url,$crawl,$at,$digest,$profile,1)
            ON CONFLICT(url,crawl,captured_at,digest,profile) DO UPDATE SET complete=1;
            """;
        AddCapture(command, capture);
        command.Parameters.AddWithValue("$profile", profile);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task RetryExhaustedCapturesAsync(string profile, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = """
            UPDATE crawl_extraction_work SET attempts=0,lease=NULL,lease_until=0
            WHERE profile=$profile AND complete=0 AND attempts>=3 AND lease_until<=$now;
            """;
        command.Parameters.AddWithValue("$profile", profile);
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.UtcTicks);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<int> CountExhaustedCapturesAsync(string profile, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM crawl_extraction_work WHERE profile=$profile AND complete=0 AND attempts>=3";
        command.Parameters.AddWithValue("$profile", profile);
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    private static void AddCapture(SqliteCommand command, CrawlCapture capture)
    {
        command.Parameters.AddWithValue("$url", capture.Url);
        command.Parameters.AddWithValue("$crawl", capture.Crawl);
        command.Parameters.AddWithValue("$at", capture.CapturedAt.ToString("O"));
        command.Parameters.AddWithValue("$digest", capture.Digest);
    }

    private static void AddLeaseTimes(SqliteCommand command)
    {
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.UtcTicks);
        command.Parameters.AddWithValue("$until", DateTimeOffset.UtcNow.AddMinutes(30).UtcTicks);
    }
}
