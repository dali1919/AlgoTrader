using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.Prediction;

namespace AlgoTrader.IntegrationTests;

public sealed class ArchiveReadInterceptor(IResearchArchive inner, Func<Task> beforeRead) : IResearchArchive
{
    public Task InitializeAsync(CancellationToken cancellationToken) => inner.InitializeAsync(cancellationToken);
    public Task SaveAsync(DocumentSnapshot snapshot, CancellationToken cancellationToken) => inner.SaveAsync(snapshot, cancellationToken);
    public Task SaveAnalyzedAsync(string id, SourceDocument document, EvidenceClaim[] claims, CancellationToken cancellationToken) =>
        inner.SaveAnalyzedAsync(id, document, claims, cancellationToken);
    public Task<ArchiveDataset> ReadWindowAsync(DateTimeOffset from, DateTimeOffset to, int limit, CancellationToken cancellationToken) =>
        inner.ReadWindowAsync(from, to, limit, cancellationToken);
    public IAsyncEnumerable<ArchiveDocumentIdentity> ReadIdentitiesAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken) =>
        inner.ReadIdentitiesAsync(from, to, cancellationToken);
    public async Task<ResearchDocument[]> ReadDocumentsAsync(IReadOnlyList<string> ids, CancellationToken cancellationToken)
    {
        await beforeRead();
        return await inner.ReadDocumentsAsync(ids, cancellationToken);
    }
}
