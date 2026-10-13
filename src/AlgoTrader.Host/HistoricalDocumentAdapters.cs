using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AlgoTrader.Infrastructure;
using AlgoTrader.Prediction;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HostV6;

// GDELT v1 daily export is a bounded, public historical feed. It does not contain article bodies.
// Its DATEADDED is the earliest defensible availability bound, not the historical event's SQLDATE.
public sealed class HistoricalDocumentAdapters(HttpClient http, string connection, ILogger<HistoricalDocumentAdapters> logger)
{
    private static readonly CultureInfo _inv = CultureInfo.InvariantCulture;
    private readonly SemaphoreSlim _gate = new(1, 1);
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = """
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
        await cmd.ExecuteNonQueryAsync(cancellationToken);
        await HistoricalDocumentIntegritySchema.InitializeAsync(connection, cancellationToken);
    }

    public async Task<ArchiveImportResult> ImportGdeltDailyAsync(ArchiveImportRequest req, CancellationToken cancellationToken)
    {
        if (req.To < req.From || req.MaxDays is < 1 or > 31 || req.MaxRowsPerDay is < 1 or > 100000 || req.From < new DateOnly(2013, 4, 1) || req.To > DateOnly.FromDateTime(DateTime.UtcNow))
        {
            throw new ArgumentException("Invalid GDELT daily archive bounds");
        }

        if (req.To.DayNumber - req.From.DayNumber + 1 > req.MaxDays)
        {
            throw new ArgumentException("Requested window exceeds MaxDays");
        }

        if (!await _gate.WaitAsync(0, cancellationToken))
        {
            throw new InvalidOperationException("Archive import already running");
        }

        var errors = new List<string>();
        int count = 0, skipped = 0, days = 0;
        try
        {
            for (var day = req.From; day <= req.To; day = day.AddDays(1))
            {
                cancellationToken.ThrowIfCancellationRequested();
                days++;
                try
                {
                    var uri = $"https://data.gdeltproject.org/events/{day:yyyyMMdd}.export.CSV.zip";
                    using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                    response.EnsureSuccessStatusCode();
                    // Bound compressed bytes to prevent excessive memory use.
                    if (response.Content.Headers.ContentLength is > 35_000_000)
                    {
                        throw new InvalidDataException("Archive exceeds compressed size cap");
                    }

                    await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
                    using var bounded = new MemoryStream();
                    var buffer = new byte[81920];
                    int n;
                    while ((n = await input.ReadAsync(buffer, cancellationToken)) > 0)
                    {
                        if (bounded.Length + n > 35_000_000)
                        {
                            throw new InvalidDataException("Archive exceeds size cap");
                        }

                        await bounded.WriteAsync(buffer.AsMemory(0, n), cancellationToken);
                    }

                    bounded.Position = 0;
                    using var zip = new ZipArchive(bounded, ZipArchiveMode.Read, leaveOpen: true);
                    var entry = zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(".CSV", StringComparison.OrdinalIgnoreCase));
                    if (entry is null || entry.Length > 400_000_000)
                    {
                        throw new InvalidDataException("Missing or oversized GDELT CSV");
                    }

                    await using var data = entry.Open();
                    using var reader = new StreamReader(data, Encoding.UTF8);
                    await using var db = new SqliteConnection(connection);
                    await db.OpenAsync(cancellationToken);
                    await using var tx = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
                    await using var cmd = db.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.CommandText = "INSERT OR IGNORE INTO historical_documents(id,provider,source_url,published_at,first_available_at,discovered_at,text,publisher,verified) VALUES($id,'gdelt-events',$url,$published,$available,$discovered,$text,'GDELT',0)";
                    foreach (var key in new[]
                    {
                        "$id",
                        "$url",
                        "$published",
                        "$available",
                        "$discovered",
                        "$text"
                    }

                    )
                    {
                        cmd.Parameters.AddWithValue(key, "");
                    }

                    cmd.Prepare();
                    int dayCount = 0;
                    for (int i = 0; i < req.MaxRowsPerDay; i++)
                    {
                        var line = await reader.ReadLineAsync(cancellationToken);
                        if (line is null)
                        {
                            break;
                        }

                        var cols = line.Split('\t');
                        // GDELT 1.0: id=0, SQLDATE=1, Actor1Name=6, Actor2Name=16, EventCode=26,
                        // Goldstein=30, NumMentions=31, AvgTone=34, DATEADDED=59, SOURCEURL=60.
                        if (cols.Length < 61 || !DateTime.TryParseExact(cols[59], "yyyyMMdd", _inv, DateTimeStyles.None, out var added) || !DateTime.TryParseExact(cols[1], "yyyyMMdd", _inv, DateTimeStyles.None, out var eventDay) || !Uri.TryCreate(cols[60], UriKind.Absolute, out var source) || source.Scheme is not ("https" or "http"))
                        {
                            skipped++;
                            continue;
                        }

                        // DATEADDED only gives day granularity: 23:59:59Z is a conservative bound.
                        var available = new DateTimeOffset(added.Date.AddDays(1).AddTicks(-1), TimeSpan.Zero);
                        var eventDate = new DateTimeOffset(eventDay.Date, TimeSpan.Zero);
                        if (eventDate > available)
                        {
                            skipped++;
                            continue;
                        }

                        var text = $"actor1:{cols[6]} actor2:{cols[16]} event_code:{cols[26]} goldstein:{cols[30]} mentions:{cols[31]} tone:{cols[34]}";
                        cmd.Parameters["$id"].Value = cols[0];
                        cmd.Parameters["$url"].Value = source.AbsoluteUri;
                        cmd.Parameters["$published"].Value = available.ToString("O"); // event date is NOT article publication date
                        cmd.Parameters["$available"].Value = available.ToString("O");
                        cmd.Parameters["$discovered"].Value = DateTimeOffset.UtcNow.ToString("O");
                        cmd.Parameters["$text"].Value = text[..Math.Min(text.Length, 4000)];
                        dayCount += await cmd.ExecuteNonQueryAsync(cancellationToken);
                    }

                    await tx.CommitAsync(cancellationToken);
                    count += dayCount;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "GDELT daily archive failed {Day}", day);
                    errors.Add($"{day:yyyy-MM-dd}: {ex.Message}");
                }
            }

            return new(days, count, skipped, errors.ToArray());
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<CrawlCapture[]> FindCommonCrawlCapturesAsync(CrawlLookupRequest request, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(request.Url, UriKind.Absolute, out var target) || target.Scheme != "https" || request.MaxIndexes is < 1 or > 12 || target.Host is "localhost" or "127.0.0.1")
        {
            throw new ArgumentException("An external HTTPS URL and 1-12 indexes are required");
        }

        using var indexesResponse = await http.GetAsync("https://index.commoncrawl.org/collinfo.json", cancellationToken);
        indexesResponse.EnsureSuccessStatusCode();
        using var indexes = JsonDocument.Parse(await indexesResponse.Content.ReadAsStringAsync(cancellationToken));
        var captures = new List<CrawlCapture>();
        foreach (var item in indexes.RootElement.EnumerateArray().Take(request.MaxIndexes))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!item.TryGetProperty("cdx-api", out var api) || !item.TryGetProperty("id", out var name))
            {
                continue;
            }

            var endpoint = api.GetString();
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var apiUri) || apiUri.Host != "index.commoncrawl.org" || apiUri.Scheme != "https")
            {
                continue;
            }

            var url = endpoint + "?url=" + Uri.EscapeDataString(target.AbsoluteUri) + "&output=json&filter=status:200";
            using var resp = await http.GetAsync(url, cancellationToken);
            if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                continue;
            }

            resp.EnsureSuccessStatusCode();
            var payload = await resp.Content.ReadAsStringAsync(cancellationToken);
            foreach (var line in payload.Split('\n', StringSplitOptions.RemoveEmptyEntries).Take(100))
            {
                using var row = JsonDocument.Parse(line);
                var r = row.RootElement;
                string Get(string key) => r.TryGetProperty(key, out var v) ? v.ToString() : "";
                if (!DateTimeOffset.TryParseExact(Get("timestamp"), "yyyyMMddHHmmss", _inv, DateTimeStyles.AssumeUniversal, out var captured) || !long.TryParse(Get("offset"), out var offset) || !long.TryParse(Get("length"), out var length) || length < 1 || length > 20_000_000)
                {
                    continue;
                }

                captures.Add(new(Get("url"), captured, name.GetString() ?? "", Get("digest"), Get("filename"), offset, length));
            }
        }

        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var tx = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
        await using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT OR IGNORE INTO commoncrawl_captures(url,crawl,captured_at,digest,warc_file,offset,length) VALUES($u,$c,$t,$d,$f,$o,$l)";
        foreach (var key in new[]
        {
            "$u",
            "$c",
            "$t",
            "$d",
            "$f",
            "$o",
            "$l"
        }

        )
        {
            cmd.Parameters.AddWithValue(key, "");
        }

        cmd.Prepare();
        foreach (var c in captures)
        {
            cmd.Parameters["$u"].Value = c.Url;
            cmd.Parameters["$c"].Value = c.Crawl;
            cmd.Parameters["$t"].Value = c.CapturedAt.ToString("O");
            cmd.Parameters["$d"].Value = c.Digest;
            cmd.Parameters["$f"].Value = c.WarcFile;
            cmd.Parameters["$o"].Value = c.Offset;
            cmd.Parameters["$l"].Value = c.Length;
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await tx.CommitAsync(cancellationToken);
        return captures.ToArray();
    }

    public async Task<ResearchDocument[]> ReadDocumentsAsync(DateTimeOffset asOf, int limit, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var cmd = db.CreateCommand();
        HistoricalDocumentResearchSql.RegisterTimestampFunctions(db);
        cmd.CommandText = HistoricalDocumentResearchSql.ReadHistoricalDocumentsSql;
        cmd.Parameters.AddWithValue("$asof", asOf.UtcDateTime.Ticks);
        cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 10000));
        var list = new List<ResearchDocument>();
        await using var r = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await r.ReadAsync(cancellationToken))
        {
            list.Add(new(r.GetString(0), r.GetString(1), DateTimeOffset.Parse(r.GetString(2), _inv), DateTimeOffset.Parse(r.GetString(3), _inv), r.GetString(4), r.GetString(5), false));
        }

        return list.ToArray();
    }
}

