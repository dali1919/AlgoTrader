using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface IArchiveDocumentProjectionStore
{
    // Projection, native source version, extraction provenance and journal completion commit together.
    Task<int> SaveAsync(DocumentArchiveInput input, string documentId, string provider, string url, DateTimeOffset availableAt,
        string text, string publisher, string extractor, bool versioned, CancellationToken cancellationToken,
        string? gdeltRawLine = null, DocumentExtractionManifest? extractionManifest = null);
}
