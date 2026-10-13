using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.HostV6;

public sealed class CommonCrawlWarcReader(HttpClient http, string connection, ILogger<CommonCrawlWarcReader> logger)
{
    internal const string ExtractorVersion = "commoncrawl-warc-v2";
    private readonly SqliteDocumentIngestionStore _ingestion = new(connection);
    private readonly DocumentArchiveFetcher _fetcher = new(http, connection);
    private readonly HistoricalDocumentAdapters _adapter = new(http, connection, NullLogger<HistoricalDocumentAdapters>.Instance);

    public async Task<CrawlExtractResult> ImportAsync(CrawlExtractRequest request, CancellationToken cancellationToken)
    {
        if (request.MaxCaptures is < 1 or > 200 || request.MaxTextCharacters is < 1000 or > 100000)
        {
            throw new ArgumentOutOfRangeException(nameof(request));
        }
        var captures = new List<CrawlCapture>();
        await using (var db = new SqliteConnection(connection))
        {
            await db.OpenAsync(cancellationToken);
            await using var command = db.CreateCommand();
            command.CommandText = "SELECT url,captured_at,crawl,digest,warc_file,offset,length FROM commoncrawl_captures ORDER BY captured_at LIMIT $n";
            command.Parameters.AddWithValue("$n", request.MaxCaptures);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                captures.Add(new(reader.GetString(0), DateTimeOffset.Parse(reader.GetString(1)), reader.GetString(2),
                    reader.GetString(3), reader.GetString(4), reader.GetInt64(5), reader.GetInt64(6)));
            }
        }
        var runId = await _ingestion.BeginRunAsync("commoncrawl", "extract", JsonSerializer.Serialize(request), cancellationToken);
        var errors = new List<string>();
        int imported = 0, skipped = 0;
        foreach (var capture in captures)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DocumentArchiveInput? input = null;
            try
            {
                ValidateCapture(capture);
                var url = "https://data.commoncrawl.org/" + capture.WarcFile;
                input = await _fetcher.FetchAsync(runId, "cc-warc", url, JsonSerializer.Serialize(capture),
                    ExtractorVersion, cancellationToken, capture.Offset, capture.Length);
                var result = await ProcessAsync(input, request.MaxTextCharacters, cancellationToken);
                imported += result.Imported;
                skipped += result.Skipped;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                if (input is null)
                {
                    var itemId = await _ingestion.BeginItemAsync(runId, "cc-invalid-capture", "https://data.commoncrawl.org/",
                        JsonSerializer.Serialize(capture), cancellationToken);
                    await _ingestion.CompleteItemAsync(itemId, "quarantined", HistoricalDocumentAdapters.GetRejectionReason(exception), cancellationToken);
                }
                else
                {
                    await _adapter.RejectAsync(input, HistoricalDocumentAdapters.GetRejectionReason(exception), cancellationToken);
                }
                logger.LogWarning(exception, "WARC extraction failed for {Url}", capture.Url);
                errors.Add(capture.Url + ": " + exception.GetType().Name);
            }
        }
        await _ingestion.FinishRunAsync(runId, cancellationToken);
        return new(captures.Count, imported, skipped, errors.ToArray(), runId);
    }

    internal async Task<CrawlExtractResult> ProcessAsync(DocumentArchiveInput input, int maxTextCharacters, CancellationToken cancellationToken)
    {
        HistoricalDocumentAdapters.RequireComplete(input);
        var item = (await _ingestion.GetItemAsync(input.ItemId, cancellationToken))!;
        var capture = JsonSerializer.Deserialize<CrawlCapture>(item.PayloadJson)
            ?? throw new InvalidDataException("Missing WARC capture metadata");
        ValidateCapture(capture);
        if (input.Capture.SourceUrl != "https://data.commoncrawl.org/" + capture.WarcFile
            || input.Capture.RawBytes!.LongLength != capture.Length)
        {
            throw new InvalidDataException("WARC input identity mismatch");
        }
        using var bytes = new MemoryStream(input.Capture.RawBytes);
        using var gzip = new GZipStream(bytes, CompressionMode.Decompress);
        using var expanded = new MemoryStream();
        var buffer = new byte[16384];
        int read;
        while ((read = await gzip.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (expanded.Length + read > 12_000_000)
            {
                throw new InvalidDataException("Decompressed WARC too large");
            }
            await expanded.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }
        var expandedBytes = expanded.ToArray();
        ValidateWarcIdentity(expandedBytes, capture);
        var text = ExtractReadableText(ParseHtmlPayload(expandedBytes), maxTextCharacters);
        if (text.Length < 80)
        {
            await _adapter.CompleteAsync(input, "quarantined", "InsufficientReadableText", cancellationToken);
            return new(1, 0, 1, [], item.RunId);
        }
        var documentId = "cc:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes(capture.Url + "|" + capture.CapturedAt.ToString("O"))))[..32];
        var inserted = await new ArchiveDocumentProjectionStore(connection).SaveAsync(input, documentId, "commoncrawl-warc",
            capture.Url, capture.CapturedAt, text, new Uri(capture.Url).Host, ExtractorVersion, true, cancellationToken);
        return new(1, inserted, 0, [], item.RunId);
    }

    internal static void ValidateCapture(CrawlCapture capture)
    {
        if (capture.Offset < 0 || capture.Length is < 1 or > 8_000_000 || capture.Offset > long.MaxValue - capture.Length
            || !Regex.IsMatch(capture.WarcFile, @"^crawl-data/[a-zA-Z0-9_./-]+\.warc\.gz$") || capture.WarcFile.Contains("..")
            || !Uri.TryCreate(capture.Url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")
            || uri.UserInfo.Length != 0 || capture.CapturedAt > DateTimeOffset.UtcNow)
        {
            throw new InvalidDataException("Invalid WARC range, path or metadata");
        }
    }

    private static void ValidateWarcIdentity(byte[] raw, CrawlCapture capture)
    {
        var prefix = Encoding.UTF8.GetString(raw, 0, Math.Min(raw.Length, 20000));
        var end = prefix.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        if (end < 0)
        {
            throw new InvalidDataException("Missing bounded WARC headers");
        }
        var headers = prefix[..end];
        var targets = Regex.Matches(headers, @"(?im)^WARC-Target-URI:[ \t]*([^\r\n]+)", RegexOptions.None, TimeSpan.FromSeconds(2));
        var dates = Regex.Matches(headers, @"(?im)^WARC-Date:[ \t]*([^\r\n]+)", RegexOptions.None, TimeSpan.FromSeconds(2));
        if (targets.Count != 1 || dates.Count != 1
            || !Uri.TryCreate(targets[0].Groups[1].Value.Trim(), UriKind.Absolute, out var target)
            || target.AbsoluteUri != new Uri(capture.Url).AbsoluteUri
            || !DateTimeOffset.TryParse(dates[0].Groups[1].Value.Trim(), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var recordedAt)
            || recordedAt.UtcTicks / TimeSpan.TicksPerSecond != capture.CapturedAt.UtcTicks / TimeSpan.TicksPerSecond)
        {
            throw new InvalidDataException("WARC target/date does not match the selected index capture");
        }
    }

    public static string ParseHtmlPayload(byte[] raw)
    {
        var s = Encoding.UTF8.GetString(raw);
        if (!s.StartsWith("WARC/", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Not a WARC record");
        }

        var warcEnd = s.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        if (warcEnd < 0 || warcEnd > 20000 || !s[..warcEnd].Contains("WARC-Type: response", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Not a response record");
        }

        var httpStart = warcEnd + 4;
        var httpEnd = s.IndexOf("\r\n\r\n", httpStart, StringComparison.Ordinal);
        if (httpEnd < 0 || httpEnd - httpStart > 20000)
        {
            throw new InvalidDataException("Invalid HTTP headers");
        }

        var headers = s[httpStart..httpEnd];
        if (!Regex.IsMatch(headers, @"^HTTP/\S+ 200\b") || !Regex.IsMatch(headers, @"(?im)^content-type:\s*(text/html|application/xhtml\+xml)"))
        {
            throw new InvalidDataException("Not a successful HTML response");
        }

        if (Regex.IsMatch(headers, @"(?im)^content-encoding:\s*(gzip|br|deflate)"))
        {
            throw new InvalidDataException("Nested content encoding unsupported");
        }

        return s[(httpEnd + 4)..];
    }

    public static string ExtractReadableText(string html, int maxChars)
    {
        if (maxChars is < 1000 or > 100000)
        {
            throw new ArgumentOutOfRangeException(nameof(maxChars));
        }

        html = Regex.Replace(html, @"(?is)<(script|style|noscript|svg|nav|footer|header)[^>]*>.*?</\1>", " ", RegexOptions.None, TimeSpan.FromSeconds(2));
        html = Regex.Replace(html, @"(?is)<[^>]+>", " ", RegexOptions.None, TimeSpan.FromSeconds(2));
        html = WebUtility.HtmlDecode(html);
        html = Regex.Replace(html, @"\s+", " ", RegexOptions.None, TimeSpan.FromSeconds(2)).Trim();
        return html.Length > maxChars ? html[..maxChars] : html;
    }
}

