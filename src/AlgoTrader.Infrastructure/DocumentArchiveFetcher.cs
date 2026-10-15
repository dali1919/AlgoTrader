using AlgoTrader.Application.Ports;
using System.Net;
using System.Net.Http.Headers;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public sealed class DocumentArchiveFetcher(HttpClient http, IDocumentProvenanceStore provenance, IDocumentIngestionStore ingestion)
{
    public const int MaximumBytes = 20_000_000;
    private readonly IDocumentProvenanceStore _provenance = provenance;
    private readonly IDocumentIngestionStore _ingestion = ingestion;

    public async Task<DocumentArchiveInput> FetchAsync(string runId, string kind, string url, string payloadJson,
        string extractorVersion, CancellationToken cancellationToken, long? offset = null, long? length = null)
    {
        var attemptId = await _provenance.BeginAttemptAsync(url, extractorVersion, DateTimeOffset.UtcNow, cancellationToken);
        var itemId = await _ingestion.BeginItemAsync(runId, kind, url, payloadJson, cancellationToken, id: attemptId);
        var captureId = Guid.NewGuid().ToString("N");
        byte[]? bytes = null;
        int? status = null;
        string? media = null;
        string? etag = null;
        DateTimeOffset? modified = null;
        var responseUrl = url;
        var complete = false;
        string? error = null;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (offset.HasValue && length.HasValue)
            {
                request.Headers.Range = new RangeHeaderValue(offset.Value, checked(offset.Value + length.Value - 1));
            }
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            status = (int)response.StatusCode;
            responseUrl = response.RequestMessage?.RequestUri?.AbsoluteUri ?? url;
            media = response.Content.Headers.ContentType?.MediaType;
            etag = response.Headers.ETag?.ToString();
            modified = response.Content.Headers.LastModified;
            var cap = (int)Math.Min(length ?? MaximumBytes, MaximumBytes);
            if (response.StatusCode != HttpStatusCode.NotModified
                && (response.Content.Headers.ContentLength is null || response.Content.Headers.ContentLength <= cap))
            {
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var output = new MemoryStream();
                var buffer = new byte[16384];
                int read;
                while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    var allowed = Math.Min(read, cap - (int)output.Length);
                    await output.WriteAsync(buffer.AsMemory(0, allowed), cancellationToken);
                    if (allowed != read)
                    {
                        error = "ResponseExceedsByteLimit";
                        break;
                    }
                }
                bytes = output.ToArray();
                complete = error is null && (response.Content.Headers.ContentLength is not { } expected || expected == bytes.Length);
            }
            else
            {
                error = "MissingOrOversizedBody";
            }
            if (!response.IsSuccessStatusCode)
            {
                error ??= "HttpStatus:" + status;
            }
            if (offset.HasValue)
            {
                if (response.StatusCode != HttpStatusCode.PartialContent || response.Content.Headers.ContentRange?.From != offset
                    || response.Content.Headers.ContentRange?.To != checked(offset + length - 1) || bytes?.LongLength != length)
                {
                    error ??= "InvalidWarcRange";
                    complete = false;
                }
            }
            else if (response.StatusCode == HttpStatusCode.PartialContent || response.Content.Headers.ContentRange is not null)
            {
                error ??= "UnexpectedPartialResponse";
                complete = false;
            }
            if (bytes is null || !complete)
            {
                error ??= "IncompleteBody";
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            error = exception.GetType().Name;
        }
        var capture = new DocumentFetchCapture(captureId, url, responseUrl, DateTimeOffset.UtcNow, status,
            media, etag, modified, bytes, complete, error);
        await _provenance.SaveCaptureAsync(capture, cancellationToken);
        await _ingestion.AttachCaptureAsync(itemId, captureId, cancellationToken);
        return new(itemId, attemptId, capture);
    }
}
