using AlgoTrader.Domain;

namespace AlgoTrader.HostV6;

public interface IResearchArchive
{
    Task InitializeAsync(CancellationToken cancellationToken);
    Task SaveAnalyzedAsync(string id, SourceDocument document, AlgoTrader.Prediction.EvidenceClaim[] claims, CancellationToken cancellationToken);
    Task SaveAsync(DocumentSnapshot snapshot, CancellationToken cancellationToken);
    Task<ArchiveDataset> ReadWindowAsync(DateTimeOffset from, DateTimeOffset to, int limit, CancellationToken cancellationToken);
    // Enumerate the complete window without materializing full text. Exact reads hydrate only the global sample.
    IAsyncEnumerable<ArchiveDocumentIdentity> ReadIdentitiesAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken);
    // Return retained IDs in request order; absent IDs are omitted. Callers validate completeness against the index.
    Task<AlgoTrader.Prediction.ResearchDocument[]> ReadDocumentsAsync(IReadOnlyList<string> ids, CancellationToken cancellationToken);
}
