using AlgoTrader.Domain;

namespace AlgoTrader.HostV6;

public interface IResearchArchive
{
    Task InitializeAsync(CancellationToken cancellationToken);
    Task SaveAnalyzedAsync(string id, SourceDocument document, AlgoTrader.Prediction.EvidenceClaim[] claims, CancellationToken cancellationToken);
    Task SaveAsync(DocumentSnapshot snapshot, CancellationToken cancellationToken);
    Task<ArchiveDataset> ReadWindowAsync(DateTimeOffset from, DateTimeOffset to, int limit, CancellationToken cancellationToken);
}
