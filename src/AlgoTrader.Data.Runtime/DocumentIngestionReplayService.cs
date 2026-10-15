using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Infrastructure;

namespace AlgoTrader.HostV6;

public sealed class DocumentIngestionReplayService(IDocumentCollectionStore documents, HistoricalDocumentAdapters adapter, CommonCrawlWarcReader reader)
{
    public async Task<DocumentIngestionRun> ReplayAsync(DocumentReplayRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.ReplayKey) || request.ReplayKey.Length > 128
            || request.MaxRows is < 1 or > 100000 || request.MaxTextCharacters is < 1000 or > 100000)
        {
            throw new ArgumentException("Invalid replay bounds or idempotency key.");
        }
        var ingestion = documents.Ingestion;
        var provenance = documents.Provenance;
        var original = await ingestion.GetItemAsync(request.ItemId, cancellationToken)
            ?? throw new KeyNotFoundException("Ingestion item not found.");
        // Row-level rejects refer to their containing archive/index rather than inventing a HTTP body.
        while (original.Kind is "gdelt-row" or "cc-index-row")
        {
            original = await ingestion.GetItemAsync(original.ParentItemId ?? "", cancellationToken)
                ?? throw new InvalidDataException("Parent archive item is missing.");
        }
        if (original.Kind is not ("gdelt-archive" or "cc-warc" or "cc-index"))
        {
            throw new InvalidOperationException("This item requires source-specific rediscovery, not standalone raw replay.");
        }
        var capture = original.CaptureId is null ? null : await provenance.GetCaptureAsync(original.CaptureId, cancellationToken);
        if (capture is null || !capture.RawComplete || capture.RawBytes is null || capture.Error is not null)
        {
            throw new InvalidOperationException("No complete successful raw input is available; fetch a new source capture.");
        }
        var runId = "replay-" + ContentFingerprint.ComputeSha256Hex(request.ReplayKey);
        var settings = JsonSerializer.Serialize(new
        {
            Request = request,
            Extractor = original.Kind switch
            {
                "gdelt-archive" => HistoricalDocumentAdapters.GdeltExtractor,
                "cc-warc" => CommonCrawlWarcReader.ExtractorVersion,
                _ => CommonCrawlIndexImporter.ExtractorVersion
            }
        });
        await ingestion.BeginRunAsync("document-replay", "raw-replay", settings, cancellationToken, runId);
        var run = (await ingestion.GetRunAsync(runId, cancellationToken))!;
        if (run.FinishedAt.HasValue)
        {
            return run;
        }
        if (run.Items != 0)
        {
            throw new InvalidOperationException("Replay is active or interrupted; use a new key for an explicit new attempt.");
        }
        var attemptId = await provenance.BeginAttemptAsync(original.SourceUrl, "raw-replay-v1", DateTimeOffset.UtcNow, cancellationToken);
        var itemId = await ingestion.BeginItemAsync(runId, original.Kind, original.SourceUrl, original.PayloadJson,
            cancellationToken, original.Id, runId);
        await ingestion.AttachCaptureAsync(itemId, capture.Id, cancellationToken);
        var input = new DocumentArchiveInput(itemId, attemptId, capture);
        try
        {
            if (original.Kind == "gdelt-archive")
            {
                await adapter.ProcessGdeltAsync(input, request.MaxRows, cancellationToken);
            }
            else if (original.Kind == "cc-warc")
            {
                var result = await reader.ProcessAsync(input, request.MaxTextCharacters, cancellationToken);
                if (result.Skipped == 0)
                {
                    var replayedCapture = JsonSerializer.Deserialize<CrawlCapture>(original.PayloadJson)
                        ?? throw new InvalidDataException("Missing replayed capture identity");
                    await documents.Progress.AcknowledgeCaptureAsync(replayedCapture, CommonCrawlWarcReader.ExtractorVersion, cancellationToken);
                }
            }
            else
            {
                // The importer only parses stored bytes here; this client is never used for HTTP.
                using var offlineClient = new HttpClient();
                await new CommonCrawlIndexImporter(offlineClient, documents).ProcessAsync(input, cancellationToken);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            await adapter.RejectAsync(input, HistoricalDocumentAdapters.GetRejectionReason(exception), cancellationToken);
        }
        await ingestion.FinishRunAsync(runId, cancellationToken);
        return (await ingestion.GetRunAsync(runId, cancellationToken))!;
    }
}
