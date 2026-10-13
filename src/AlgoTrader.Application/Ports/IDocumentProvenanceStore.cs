using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface IDocumentProvenanceStore
{
    Task InitializeAsync(CancellationToken cancellationToken);
    Task<string> BeginAttemptAsync(string sourceUrl, string extractorVersion, DateTimeOffset startedAt, CancellationToken cancellationToken);
    Task SaveCaptureAsync(DocumentFetchCapture capture, CancellationToken cancellationToken);
    Task CompleteAttemptAsync(DocumentExtractionResult result, CancellationToken cancellationToken);
    Task<DocumentFetchCapture?> GetCaptureAsync(string id, CancellationToken cancellationToken);
}
