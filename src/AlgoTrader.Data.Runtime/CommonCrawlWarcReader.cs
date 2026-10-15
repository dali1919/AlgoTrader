using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AlgoTrader.Domain;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.HostV6;

public sealed class CommonCrawlWarcReader(HttpClient http, IDocumentCollectionStore documents, ILogger<CommonCrawlWarcReader> logger)
{
    internal const string ExtractorVersion = "commoncrawl-warc-v4-full-text";
    private readonly AlgoTrader.Application.Ports.IDocumentIngestionStore _ingestion = documents.Ingestion;
    private readonly DocumentArchiveFetcher _fetcher = new(http, documents.Provenance, documents.Ingestion);
    private readonly HistoricalDocumentAdapters _adapter = new(http, documents, NullLogger<HistoricalDocumentAdapters>.Instance);

    public async Task<CrawlExtractResult> ImportAsync(CrawlExtractRequest request, CancellationToken cancellationToken)
    {
        if (request.MaxCaptures is < 1 or > 200 || request.MaxTextCharacters is < 1000 or > 100000)
        {
            throw new ArgumentOutOfRangeException(nameof(request));
        }
        if (request.RetryFailures)
        {
            await documents.Progress.RetryExhaustedCapturesAsync(ExtractorVersion, cancellationToken);
        }
        var runId = await _ingestion.BeginRunAsync("commoncrawl", "extract", JsonSerializer.Serialize(request), cancellationToken);
        var errors = new List<string>();
        int imported = 0, skipped = 0, examined = 0;
        for (var index = 0; index < request.MaxCaptures; index++)
        {
            var lease = Guid.NewGuid().ToString("N");
            var capture = await documents.Progress.ClaimCaptureAsync(ExtractorVersion, lease, cancellationToken);
            if (capture is null)
            {
                break;
            }
            examined++;
            var success = false;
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
                success = result.Skipped == 0;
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
            finally
            {
                await documents.Progress.CompleteCaptureAsync(capture, ExtractorVersion, lease, success, CancellationToken.None);
            }
        }
        await _ingestion.FinishRunAsync(runId, cancellationToken);
        var remaining = await documents.Progress.CountUnfinishedCapturesAsync(ExtractorVersion, cancellationToken);
        var retrieval = remaining > 0 ? "partial" : "complete";
        if (remaining == 0 && examined == 0)
        {
            retrieval = "empty";
        }
        return new(examined, imported, skipped, errors.ToArray(), runId, remaining, retrieval, remaining == 0 && errors.Count == 0 && skipped == 0 ? "complete" : "partial",
            await documents.Progress.CountExhaustedCapturesAsync(ExtractorVersion, cancellationToken));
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
        var inserted = await documents.Projection.SaveAsync(input, documentId, "commoncrawl-warc",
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
        var delimiter = "\r\n\r\n"u8;
        var warcEnd = raw.AsSpan().IndexOf(delimiter);
        if (warcEnd < 0 || warcEnd > 20000)
        {
            throw new InvalidDataException("Invalid WARC headers");
        }
        var warcHeaders = Encoding.Latin1.GetString(raw, 0, warcEnd);
        if (!warcHeaders.StartsWith("WARC/", StringComparison.Ordinal)
            || !Regex.IsMatch(warcHeaders, @"(?im)^WARC-Type:\s*response\s*$"))
        {
            throw new InvalidDataException("Not a WARC response record");
        }
        var warcLength = ReadDeclaredLength(warcHeaders, required: true);
        var blockStart = warcEnd + 4;
        var remainder = raw.Length - blockStart - warcLength!.Value;
        if (remainder is not (0 or 4) || remainder == 4 && !raw.AsSpan(raw.Length - 4).SequenceEqual(delimiter))
        {
            throw new InvalidDataException("WARC declared block length differs from retained bytes");
        }
        var block = raw.AsSpan(blockStart, warcLength.Value);
        var httpEnd = block.IndexOf(delimiter);
        if (httpEnd < 0 || httpEnd > 20000)
        {
            throw new InvalidDataException("Invalid HTTP headers");
        }
        var headers = Encoding.Latin1.GetString(block[..httpEnd]);
        if (!Regex.IsMatch(headers, @"^HTTP/\S+ 200\b")
            || !Regex.IsMatch(headers, @"(?im)^content-type:\s*(text/html|application/xhtml\+xml)(?:[;\s]|$)"))
        {
            throw new InvalidDataException("Not a successful HTML response");
        }
        if (Regex.IsMatch(headers, @"(?im)^content-encoding:\s*(?!identity\s*$)\S+")
            || Regex.IsMatch(headers, @"(?im)^transfer-encoding:\s*\S+"))
        {
            throw new InvalidDataException("Nested content or transfer encoding unsupported");
        }
        var body = block[(httpEnd + 4)..];
        var httpLength = ReadDeclaredLength(headers, required: false);
        if (httpLength is not null && httpLength != body.Length)
        {
            throw new InvalidDataException("HTTP declared body length differs from retained bytes");
        }
        var charset = Regex.Match(headers, @"(?im)^content-type:[^\r\n]*charset\s*=\s*[""']?([^\s;""'\r\n]+)").Groups[1].Value.ToLowerInvariant();
        if (charset is "iso-8859-1" or "latin1")
        {
            return Encoding.Latin1.GetString(body);
        }
        if (charset is not ("" or "utf-8" or "utf8" or "us-ascii"))
        {
            throw new InvalidDataException("Unsupported archive HTML charset");
        }
        try
        {
            return new UTF8Encoding(false, true).GetString(body);
        }
        catch (DecoderFallbackException exception)
        {
            throw new InvalidDataException("Invalid UTF-8 archive HTML", exception);
        }
    }

    private static int? ReadDeclaredLength(string headers, bool required)
    {
        var lengths = Regex.Matches(headers, @"(?im)^content-length:\s*([0-9]+)\s*$");
        if (lengths.Count == 0 && !required)
        {
            return null;
        }
        if (lengths.Count != 1 || !int.TryParse(lengths[0].Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var length))
        {
            throw new InvalidDataException("Missing, duplicate or invalid archive content length");
        }
        return length;
    }

    public static string ExtractReadableText(string? html, int maxChars)
    {
        if (maxChars is < 1000 or > 100000)
        {
            throw new ArgumentOutOfRangeException(nameof(maxChars));
        }

        var text = ArticleHtmlTextExtractor.ExtractText(html);
        return text;
    }
}
