using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface IDocumentIngestionStore
{
    Task InitializeAsync(CancellationToken cancellationToken);
    Task<string> BeginRunAsync(string provider, string operation, string settingsJson, CancellationToken cancellationToken, string? id = null);
    Task<string> BeginItemAsync(string runId, string kind, string sourceUrl, string payloadJson, CancellationToken cancellationToken,
        string? parentItemId = null, string? id = null);
    Task AttachCaptureAsync(string itemId, string captureId, CancellationToken cancellationToken);
    Task CompleteItemAsync(string itemId, string status, string? reason, CancellationToken cancellationToken);
    Task FinishRunAsync(string runId, CancellationToken cancellationToken);
    Task<DocumentIngestionItem?> GetItemAsync(string itemId, CancellationToken cancellationToken);
    Task<DocumentIngestionRun?> GetRunAsync(string runId, CancellationToken cancellationToken);
    Task<DocumentIngestionRun[]> ReadRunsAsync(int limit, CancellationToken cancellationToken);
    Task<DocumentIngestionItem[]> ReadItemsAsync(string runId, bool issuesOnly, int limit, CancellationToken cancellationToken, int offset = 0);
}
