using AlgoTrader.Domain;

namespace AlgoTrader.Application;
public interface IRepository
{
    Task<SourceDocument?> FindDocumentAsync(string id, CancellationToken ct);
    Task<bool> HasSignalAsync(string id, string model, CancellationToken ct);
    Task InitializeAsync(CancellationToken ct);
    Task<bool> SaveDocumentAsync(SourceDocument doc, CancellationToken ct);
    Task SaveSignalAsync(SignalRecord signal, CancellationToken ct);
    Task<IReadOnlyList<SignalRecord>> LatestSignalsAsync(int take, CancellationToken ct);
    Task<IReadOnlyList<SourceDocument>> LatestDocumentsAsync(int take, CancellationToken ct);
}
