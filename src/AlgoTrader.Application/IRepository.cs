using AlgoTrader.Domain;

namespace AlgoTrader.Application;

public interface IRepository
{
    Task<SourceDocument?> FindDocumentAsync(string id, CancellationToken cancellationToken);
    Task<bool> HasSignalAsync(string id, string model, CancellationToken cancellationToken);
    Task InitializeAsync(CancellationToken cancellationToken);
    Task<bool> SaveDocumentAsync(SourceDocument doc, CancellationToken cancellationToken);
    Task SaveSignalAsync(SignalRecord signal, CancellationToken cancellationToken);
    Task<IReadOnlyList<SignalRecord>> LatestSignalsAsync(int take, CancellationToken cancellationToken);
    Task<IReadOnlyList<SourceDocument>> LatestDocumentsAsync(int take, CancellationToken cancellationToken);
}
