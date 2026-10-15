using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.Prediction;

namespace AlgoTrader.IntegrationTests;

public sealed class ObservedDocumentCollectionStore(IDocumentCollectionStore inner) : IDocumentCollectionStore
{
    public IDocumentCatalogReader Catalog => inner.Catalog;
    public IArchiveProgressStore Progress => inner.Progress;
    public ISecReportPersistence SecReports => inner.SecReports;
    public AlgoTrader.Persistence.IAnalysisInputVerifier InputVerifier => inner.InputVerifier;
    public IDocumentEvidenceReader Evidence => inner.Evidence;
    public IDocumentSourceReader Sources => inner.Sources;
    public IDocumentContentReader Content => inner.Content;
    public IDocumentManifestReader Manifests => inner.Manifests;
    public int ArchiveCommits { get; private set; }
    public IDocumentIngestionStore Ingestion => inner.Ingestion;
    public IDocumentProvenanceStore Provenance => inner.Provenance;
    public IArchiveDocumentProjectionStore Projection => inner.Projection;
    public IFedDocumentStore Fed => inner.Fed;
    public Task InitializeAsync(CancellationToken cancellationToken) => inner.InitializeAsync(cancellationToken);

    public Task CompleteArchiveAsync(DocumentArchiveInput input, string status, string? reason, CancellationToken cancellationToken)
    {
        ArchiveCommits++;
        return inner.CompleteArchiveAsync(input, status, reason, cancellationToken);
    }

    public Task SaveCrawlCaptureAsync(CrawlCapture capture, string rowItemId, CancellationToken cancellationToken) =>
        inner.SaveCrawlCaptureAsync(capture, rowItemId, cancellationToken);

    public Task<CrawlCapture[]> ReadCrawlCapturesAsync(int limit, CancellationToken cancellationToken) => inner.ReadCrawlCapturesAsync(limit, cancellationToken);
    public Task<ResearchDocument[]> ReadDocumentsAsync(DateTimeOffset asOf, int limit, CancellationToken cancellationToken) => inner.ReadDocumentsAsync(asOf, limit, cancellationToken);
}
