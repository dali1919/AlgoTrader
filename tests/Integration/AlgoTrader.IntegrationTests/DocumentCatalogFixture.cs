using System.Text;
using AlgoTrader.Application;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;

namespace AlgoTrader.IntegrationTests;

internal static class DocumentCatalogFixture
{
    internal static async Task<string> SaveAsync(IDocumentCollectionStore store, string id, string url, string text,
        DateTimeOffset published, DateTimeOffset captured, string status = "complete", DocumentExtractionManifest? manifest = null,
        string extractor = "fixture-v1", byte[]? raw = null)
    {
        var run = await store.Ingestion.BeginRunAsync("fed", "catalog-fixture", "{}", CancellationToken.None);
        var attempt = await store.Provenance.BeginAttemptAsync(url, extractor, captured, CancellationToken.None);
        var item = await store.Ingestion.BeginItemAsync(run, "fed-fetch", url, "{}", CancellationToken.None, id: attempt);
        var capture = Guid.NewGuid().ToString("N");
        var bytes = raw ?? Encoding.UTF8.GetBytes(text);
        await store.Provenance.SaveCaptureAsync(new(capture, url, url, captured, 200, "text/html", "\"retained\"", null, bytes, true, null), CancellationToken.None);
        await store.Ingestion.AttachCaptureAsync(item, capture, CancellationToken.None);
        manifest ??= new("html", true, null, null, 0, 0, false, new string('A', 64), []);
        var fetch = new WebDocumentFetchResult(true, false, text, [], "\"retained\"", null,
            manifest.Format == "pdf" ? "application/pdf" : "text/html", status != "complete", status == "complete" ? null : "OcrRequired", bytes, url, 200, true, manifest);
        await store.Fed.PersistDocumentAsync(id, url, "Policy statement", published, text, "announcement", status, null,
            fetch.EntityTag, null, captured, CancellationToken.None, new(attempt, capture, captured, fetch), "archive-or-url-inferred", null, extractor);
        await store.Ingestion.FinishRunAsync(run, CancellationToken.None);
        return (await store.Fed.FindExistingAsync(url, CancellationToken.None))!.Id;
    }

    internal static DocumentExtractionManifest PdfManifest(string text, string outcome) => new("pdf", true, 1, 1,
        outcome == "failed" ? 1 : 0, outcome == "ocr_required" ? 1 : 0, false, new string('B', 64),
        [new(1, outcome, 0, Encoding.UTF8.GetByteCount(text), ContentFingerprint.ComputeSha256Hex(text), "native")]);
}
