using System.Globalization;
using System.Text;
using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.HostV6;

public sealed class CommonCrawlIndexImporter(HttpClient http, IDocumentCollectionStore documents)
{
    internal const string ExtractorVersion = "commoncrawl-index-v2-legacy-diagnostics";
    private readonly AlgoTrader.Application.Ports.IDocumentIngestionStore _ingestion = documents.Ingestion;
    private readonly DocumentArchiveFetcher _fetcher = new(http, documents.Provenance, documents.Ingestion);
    private readonly HistoricalDocumentAdapters _adapter = new(http, documents, NullLogger<HistoricalDocumentAdapters>.Instance);

    public async Task<CrawlLookupResult> FindAsync(CrawlLookupRequest request, CancellationToken cancellationToken)
    {
        ValidateRequest(request);
        var target = new Uri(request.Url);
        var runId = await _ingestion.BeginRunAsync("commoncrawl", "lookup", JsonSerializer.Serialize(request), cancellationToken);
        var captures = new List<CrawlCapture>();
        var diagnostics = new List<CrawlIndexDiagnostic>();
        var errors = new List<string>();
        int? nextIndex = null;
        var selection = Array.Empty<string>();
        var collection = await FetchWithRetryAsync(runId, "cc-collections", "https://index.commoncrawl.org/collinfo.json",
            JsonSerializer.Serialize(request), cancellationToken);
        try
        {
            HistoricalDocumentAdapters.RequireComplete(collection);
            using var indexes = JsonDocument.Parse(collection.Capture.RawBytes!);
            var selected = new List<(string Id, Uri Endpoint)>();
            foreach (var item in indexes.RootElement.EnumerateArray())
            {
                var name = item.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "";
                if (!item.TryGetProperty("cdx-api", out var api)
                    || !Uri.TryCreate(api.GetString(), UriKind.Absolute, out var endpoint)
                    || endpoint.Host != "index.commoncrawl.org" || endpoint.Scheme != "https" || endpoint.UserInfo.Length != 0
                    || !endpoint.IsDefaultPort || endpoint.Query.Length != 0 || endpoint.Fragment.Length != 0
                    || !System.Text.RegularExpressions.Regex.IsMatch(name, @"^CC-MAIN-[0-9]{4}(?:-(?:[0-9]{2}|[0-9]{4}))?$")
                    || endpoint.AbsolutePath != "/" + name + "-index")
                {
                    var rejected = await _ingestion.BeginItemAsync(runId, "cc-index-descriptor", collection.Capture.SourceUrl,
                        item.GetRawText(), cancellationToken, collection.ItemId);
                    await _ingestion.AttachCaptureAsync(rejected, collection.Capture.Id, cancellationToken);
                    await _ingestion.CompleteItemAsync(rejected, "quarantined", "InvalidIndexDescriptor", cancellationToken);
                    errors.Add("InvalidIndexDescriptor");
                    continue;
                }
                var firstYear = int.Parse(name.AsSpan(8, 4), CultureInfo.InvariantCulture);
                var lastYear = name.Length == 17 ? int.Parse(name.AsSpan(13, 4), CultureInfo.InvariantCulture) : firstYear;
                if (item.TryGetProperty("from", out var from) && DateTimeOffset.TryParse(from.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var startsAt))
                {
                    firstYear = startsAt.Year;
                }
                if (item.TryGetProperty("to", out var to) && DateTimeOffset.TryParse(to.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var endsAt))
                {
                    lastYear = endsAt.Year;
                }
                if ((request.CrawlIds is null || request.CrawlIds.Contains(name, StringComparer.Ordinal))
                    && (!request.FromYear.HasValue || lastYear >= request.FromYear)
                    && (!request.ToYear.HasValue || firstYear <= request.ToYear))
                {
                    selected.Add((name, endpoint));
                }
            }
            selected.Sort((left, right) => StringComparer.Ordinal.Compare(right.Id, left.Id));
            selection = selected.Select(index => index.Id).ToArray();
            if (request.CrawlIds is not null)
            {
                errors.AddRange(request.CrawlIds.Except(selected.Select(index => index.Id)).Select(id => "UnknownOrExcludedIndex:" + id));
            }
            if (request.IndexOffset > selected.Count)
            {
                errors.Add("IndexOffsetExceedsSelection");
            }
            if (request.IndexOffset + request.MaxIndexes < selected.Count)
            {
                nextIndex = request.IndexOffset + request.MaxIndexes;
            }
            foreach (var index in selected.Skip(request.IndexOffset).Take(request.MaxIndexes))
            {
                var query = index.Endpoint.AbsoluteUri + "?url=" + Uri.EscapeDataString(target.AbsoluteUri) + "&filter=status:200&pageSize=1";
                var settings = JsonSerializer.Serialize(new
                {
                    Crawl = index.Id,
                    Target = target.AbsoluteUri
                });
                var metadata = await FetchWithRetryAsync(runId, "cc-index-pages", query + "&showNumPages=true", settings, cancellationToken);
                int? totalPages = null;
                var found = 0;
                var page = request.Page;
                var rejected = 0;
                var unsupported = 0;
                try
                {
                    if (IsConfirmedEmpty(metadata))
                    {
                        await _adapter.CompleteAsync(metadata, "empty", "NoCapturesForIndex", cancellationToken);
                        diagnostics.Add(new(index.Id, "empty", page, null, 0, 0, null));
                        continue;
                    }
                    HistoricalDocumentAdapters.RequireComplete(metadata);
                    using (var pages = JsonDocument.Parse(metadata.Capture.RawBytes!))
                    {
                        totalPages = pages.RootElement.ValueKind == JsonValueKind.Number
                            ? pages.RootElement.GetInt32() : pages.RootElement.GetProperty("pages").GetInt32();
                    }
                    if (totalPages < 0 || totalPages == 0 && page != 0 || totalPages > 0 && page >= totalPages)
                    {
                        throw new InvalidDataException("InvalidIndexPageBounds");
                    }
                    await _adapter.CompleteAsync(metadata, "accepted", null, cancellationToken);
                    for (var read = 0; read < request.MaxPagesPerIndex && page < totalPages; read++, page++)
                    {
                        var input = await FetchWithRetryAsync(runId, "cc-index", query + "&output=json&page=" + page, settings, cancellationToken);
                        try
                        {
                            var result = await ParsePageAsync(input, cancellationToken);
                            captures.AddRange(result.Captures);
                            found += result.Captures.Length;
                            rejected += result.Rejected;
                            unsupported += result.Unsupported;
                        }
                        catch (Exception exception) when (exception is not OperationCanceledException)
                        {
                            await _adapter.RejectAsync(input, HistoricalDocumentAdapters.GetRejectionReason(exception), cancellationToken);
                            throw;
                        }
                    }
                    var more = page < totalPages;
                    diagnostics.Add(new(index.Id, more || rejected > 0 ? "partial" : found == 0 ? "empty" : "complete",
                        request.Page, more ? page : null, totalPages, found, rejected > 0 ? "QuarantinedIndexRows:" + rejected
                            + (unsupported > 0 ? ";UnsupportedLegacyArcFormat:" + unsupported : "") : null));
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // A successful page count remains successful if a later data page fails.
                    var item = await _ingestion.GetItemAsync(metadata.ItemId, cancellationToken);
                    if (item?.Status == "pending")
                    {
                        await _adapter.RejectAsync(metadata, HistoricalDocumentAdapters.GetRejectionReason(exception), cancellationToken);
                    }
                    diagnostics.Add(new(index.Id, found > 0 ? "partial" : "failed", request.Page, page, totalPages, found,
                        HistoricalDocumentAdapters.GetRejectionReason(exception)));
                }
            }
            await _adapter.CompleteAsync(collection, "accepted", null, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await _adapter.RejectAsync(collection, HistoricalDocumentAdapters.GetRejectionReason(exception), cancellationToken);
            errors.Add(HistoricalDocumentAdapters.GetRejectionReason(exception));
        }
        await _ingestion.FinishRunAsync(runId, cancellationToken);
        var failed = errors.Count > 0 || diagnostics.Any(index => index.Status is "failed" or "partial");
        var incomplete = failed || nextIndex is not null || diagnostics.Any(index => index.NextPage is not null);
        var retrieval = incomplete ? "partial" : "complete";
        if (errors.Count > 0 && diagnostics.Count == 0 || diagnostics.Count > 0 && diagnostics.All(index => index.Status == "failed"))
        {
            retrieval = "failed";
        }
        else if (!incomplete && captures.Count == 0)
        {
            retrieval = "empty";
        }
        return new(captures.ToArray(), runId, diagnostics.ToArray(), retrieval, incomplete ? "partial" : "complete", nextIndex, errors.ToArray(), selection);
    }

    private static void ValidateRequest(CrawlLookupRequest request)
    {
        if (!Uri.TryCreate(request.Url, UriKind.Absolute, out var target) || target.Scheme is not ("http" or "https")
            || target.UserInfo.Length != 0 || target.IsLoopback || request.MaxIndexes is < 1 or > 12
            || request.IndexOffset is < 0 or > 10000 || request.Page is < 0 or > 1000000 || request.MaxPagesPerIndex is < 1 or > 10
            || request.FromYear is < 2006 or > 2100 || request.ToYear is < 2006 or > 2100
            || request.FromYear > request.ToYear || request.CrawlIds is { Length: 0 or > 100 })
        {
            throw new ArgumentException("Invalid Common Crawl URL, historical selection or pagination bounds");
        }
    }

    private async Task<DocumentArchiveInput> FetchWithRetryAsync(string runId, string kind, string url, string settings, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            var input = await _fetcher.FetchAsync(runId, kind, url, settings, ExtractorVersion, cancellationToken);
            var transient = input.Capture.HttpStatus is 429 or >= 500 || input.Capture.HttpStatus is null;
            if (!transient || attempt == 1)
            {
                return input;
            }
            await _adapter.RejectAsync(input, input.Capture.Error ?? "TransientIndexFailure", cancellationToken);
            await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);
        }
    }

    private static bool IsConfirmedEmpty(DocumentArchiveInput input) => input.Capture.HttpStatus == 404
        && input.Capture.RawComplete && input.Capture.RawBytes is not null && input.Capture.Error == "HttpStatus:404";

    internal async Task<CrawlCapture[]> ProcessAsync(DocumentArchiveInput input, CancellationToken cancellationToken) =>
        (await ParsePageAsync(input, cancellationToken)).Captures;

    private async Task<(CrawlCapture[] Captures, int Rejected, int Unsupported)> ParsePageAsync(DocumentArchiveInput input, CancellationToken cancellationToken)
    {
        if (IsConfirmedEmpty(input))
        {
            await _adapter.CompleteAsync(input, "empty", "NoCapturesForIndex", cancellationToken);
            return ([], 0, 0);
        }
        HistoricalDocumentAdapters.RequireComplete(input);
        var parent = (await _ingestion.GetItemAsync(input.ItemId, cancellationToken))!;
        using var settings = JsonDocument.Parse(parent.PayloadJson);
        var crawl = settings.RootElement.GetProperty("Crawl").GetString() ?? "";
        var captures = new List<CrawlCapture>();
        var lines = Encoding.UTF8.GetString(input.Capture.RawBytes!).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var rejected = 0;
        var unsupported = 0;
        foreach (var line in lines)
        {
            var rowId = await _ingestion.BeginItemAsync(parent.RunId, "cc-index-row", input.Capture.SourceUrl,
                JsonSerializer.Serialize(new
                {
                    RawLine = line.Length > 50000 ? null : line,
                    Length = line.Length
                }), cancellationToken, input.ItemId);
            await _ingestion.AttachCaptureAsync(rowId, input.Capture.Id, cancellationToken);
            CrawlCapture capture;
            try
            {
                if (line.Length > 50000)
                {
                    throw new InvalidDataException("Index row exceeds limit");
                }
                using var row = JsonDocument.Parse(line);
                if (row.RootElement.ValueKind != JsonValueKind.Object)
                {
                    throw new InvalidDataException("InvalidIndexRowShape");
                }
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
                if (System.Text.RegularExpressions.Regex.IsMatch(capture.WarcFile,
                    @"^(?:parse-output/segment/[0-9]+|crawl-[0-9]+/[0-9]{4}/[0-9]{2}/[0-9]{2}/[0-9]{2})/[a-zA-Z0-9_-]+\.arc\.gz$")
                    && Uri.TryCreate(capture.Url, UriKind.Absolute, out var legacyUrl)
                    && legacyUrl.Scheme is "http" or "https" && legacyUrl.UserInfo.Length == 0)
                {
                    // Retain the raw descriptor for replay; ARC requires a separate bounded reader.
                    throw new InvalidDataException("UnsupportedLegacyArcFormat");
                }
                CommonCrawlWarcReader.ValidateCapture(capture);
            }
            catch (Exception exception) when (exception is JsonException or InvalidDataException)
            {
                await _ingestion.CompleteItemAsync(rowId, "quarantined", HistoricalDocumentAdapters.GetRejectionReason(exception), cancellationToken);
                rejected++;
                if (exception.Message == "UnsupportedLegacyArcFormat")
                {
                    unsupported++;
                }
                continue;
            }
            try
            {
                await documents.SaveCrawlCaptureAsync(capture, rowId, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                await _ingestion.CompleteItemAsync(rowId, "quarantined", HistoricalDocumentAdapters.GetRejectionReason(exception), cancellationToken);
                throw;
            }
            captures.Add(capture);
        }
        await _adapter.CompleteAsync(input, "accepted", null, cancellationToken);
        return (captures.ToArray(), rejected, unsupported);
    }
}
