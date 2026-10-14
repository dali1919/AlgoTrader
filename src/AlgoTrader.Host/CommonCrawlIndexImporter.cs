using System.Globalization;
using System.Text;
using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.HostV6;

public sealed class CommonCrawlIndexImporter(HttpClient http, string connection)
{
    internal const string ExtractorVersion = "commoncrawl-index-v1";
    private readonly SqliteDocumentIngestionStore _ingestion = new(connection);
    private readonly DocumentArchiveFetcher _fetcher = new(http, connection);
    private readonly HistoricalDocumentAdapters _adapter = new(http, connection, NullLogger<HistoricalDocumentAdapters>.Instance);

    public async Task<CrawlCapture[]> FindAsync(CrawlLookupRequest request, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(request.Url, UriKind.Absolute, out var target) || target.Scheme is not ("http" or "https") || target.UserInfo.Length != 0
            || request.MaxIndexes is < 1 or > 12 || target.IsLoopback)
        {
            throw new ArgumentException("An external HTTP or HTTPS URL and 1-12 indexes are required");
        }
        var runId = await _ingestion.BeginRunAsync("commoncrawl", "lookup", JsonSerializer.Serialize(request), cancellationToken);
        var collection = await _fetcher.FetchAsync(runId, "cc-collections", "https://index.commoncrawl.org/collinfo.json",
            JsonSerializer.Serialize(request), ExtractorVersion, cancellationToken);
        try
        {
            HistoricalDocumentAdapters.RequireComplete(collection);
            using var indexes = JsonDocument.Parse(collection.Capture.RawBytes!);
            var captures = new List<CrawlCapture>();
            foreach (var item in indexes.RootElement.EnumerateArray().Take(request.MaxIndexes))
            {
                if (!item.TryGetProperty("cdx-api", out var api) || !item.TryGetProperty("id", out var name)
                    || !Uri.TryCreate(api.GetString(), UriKind.Absolute, out var endpoint)
                    || endpoint.Host != "index.commoncrawl.org" || endpoint.Scheme != "https" || endpoint.UserInfo.Length != 0)
                {
                    var rejected = await _ingestion.BeginItemAsync(runId, "cc-index-descriptor", collection.Capture.SourceUrl,
                        item.GetRawText(), cancellationToken, collection.ItemId);
                    await _ingestion.AttachCaptureAsync(rejected, collection.Capture.Id, cancellationToken);
                    await _ingestion.CompleteItemAsync(rejected, "quarantined", "InvalidIndexDescriptor", cancellationToken);
                    continue;
                }
                var url = endpoint.AbsoluteUri + "?url=" + Uri.EscapeDataString(target.AbsoluteUri) + "&output=json&filter=status:200";
                var input = await _fetcher.FetchAsync(runId, "cc-index", url,
                    JsonSerializer.Serialize(new
                    {
                        Crawl = name.GetString(),
                        Target = target.AbsoluteUri
                    }), ExtractorVersion, cancellationToken);
                try
                {
                    captures.AddRange(await ProcessAsync(input, cancellationToken));
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    await _adapter.RejectAsync(input, HistoricalDocumentAdapters.GetRejectionReason(exception), cancellationToken);
                }
            }
            await _adapter.CompleteAsync(collection, "accepted", null, cancellationToken);
            await _ingestion.FinishRunAsync(runId, cancellationToken);
            return captures.ToArray();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await _adapter.RejectAsync(collection, HistoricalDocumentAdapters.GetRejectionReason(exception), cancellationToken);
            throw;
        }
    }

    internal async Task<CrawlCapture[]> ProcessAsync(DocumentArchiveInput input, CancellationToken cancellationToken)
    {
        if (input.Capture.HttpStatus == 404)
        {
            await _adapter.CompleteAsync(input, "empty", "NoCapturesForIndex", cancellationToken);
            return [];
        }
        HistoricalDocumentAdapters.RequireComplete(input);
        var parent = (await _ingestion.GetItemAsync(input.ItemId, cancellationToken))!;
        using var settings = JsonDocument.Parse(parent.PayloadJson);
        var crawl = settings.RootElement.GetProperty("Crawl").GetString() ?? "";
        var captures = new List<CrawlCapture>();
        var lines = Encoding.UTF8.GetString(input.Capture.RawBytes!).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        foreach (var line in lines.Take(100))
        {
            if (line.Length > 50000)
            {
                throw new InvalidDataException("Index row exceeds limit");
            }
            var rowId = await _ingestion.BeginItemAsync(parent.RunId, "cc-index-row", input.Capture.SourceUrl,
                JsonSerializer.Serialize(new
                {
                    RawLine = line
                }), cancellationToken, input.ItemId);
            await _ingestion.AttachCaptureAsync(rowId, input.Capture.Id, cancellationToken);
            CrawlCapture capture;
            try
            {
                using var row = JsonDocument.Parse(line);
                string Get(string key) => row.RootElement.TryGetProperty(key, out var value) ? value.ToString() : "";
                if (!DateTimeOffset.TryParseExact(Get("timestamp"), "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var captured)
                    || captured > DateTimeOffset.UtcNow || !long.TryParse(Get("offset"), out var offset)
                    || !long.TryParse(Get("length"), out var length) || length is < 1 or > 8_000_000 || offset < 0
                    || offset > long.MaxValue - length || Get("status") != "200")
                {
                    throw new InvalidDataException("InvalidCaptureMetadata");
                }
                // CDX searches use canonical keys; retain the actual indexed URL, not the lookup spelling.
                capture = new(Get("url"), captured, crawl, Get("digest"), Get("filename"), offset, length);
                CommonCrawlWarcReader.ValidateCapture(capture);
            }
            catch (Exception exception) when (exception is JsonException or InvalidDataException)
            {
                await _ingestion.CompleteItemAsync(rowId, "quarantined", HistoricalDocumentAdapters.GetRejectionReason(exception), cancellationToken);
                continue;
            }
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
            await SqliteDocumentIngestionStore.CompleteInTransactionAsync(db, transaction, rowId, "accepted", null, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            captures.Add(capture);
        }
        await _adapter.CompleteAsync(input, lines.Length > 100 ? "capped" : "accepted", lines.Length > 100 ? "MaxIndexRowsReached" : null, cancellationToken);
        return captures.ToArray();
    }
}
