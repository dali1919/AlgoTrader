using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteDocumentProvenanceStore(string connectionString) : IDocumentProvenanceStore
{
    public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task<string> BeginAttemptAsync(string sourceUrl, string extractorVersion, DateTimeOffset startedAt, CancellationToken cancellationToken) =>
        throw new NotImplementedException(connectionString);
    public Task SaveCaptureAsync(DocumentFetchCapture capture, CancellationToken cancellationToken) => throw new NotImplementedException();
    public Task CompleteAttemptAsync(DocumentExtractionResult result, CancellationToken cancellationToken) => throw new NotImplementedException();
    public Task<DocumentFetchCapture?> GetCaptureAsync(string id, CancellationToken cancellationToken) => throw new NotImplementedException();
}
