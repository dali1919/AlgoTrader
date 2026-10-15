using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.Prediction;

namespace AlgoTrader.HostV6;

public interface IDocumentCollectionStore
{
    IDocumentCatalogReader Catalog
    {
        get;
    }
    IArchiveProgressStore Progress
    {
        get;
    }
    IDocumentIngestionStore Ingestion
    {
        get;
    }
    IDocumentProvenanceStore Provenance
    {
        get;
    }
    IArchiveDocumentProjectionStore Projection
    {
        get;
    }
    IFedDocumentStore Fed
    {
        get;
    }
    IDocumentContentReader Content
    {
        get;
    }
    IDocumentManifestReader Manifests
    {
        get;
    }
    AlgoTrader.Persistence.IAnalysisInputVerifier InputVerifier
    {
        get;
    }
    ISecReportPersistence SecReports
    {
        get;
    }
    IDocumentEvidenceReader Evidence
    {
        get;
    }
    IDocumentSourceReader Sources
    {
        get;
    }
    Task InitializeAsync(CancellationToken cancellationToken);
    Task CompleteArchiveAsync(DocumentArchiveInput input, string status, string? reason, CancellationToken cancellationToken);
    Task SaveCrawlCaptureAsync(CrawlCapture capture, string rowItemId, CancellationToken cancellationToken);
    Task<CrawlCapture[]> ReadCrawlCapturesAsync(int limit, CancellationToken cancellationToken);
    Task<ResearchDocument[]> ReadDocumentsAsync(DateTimeOffset asOf, int limit, CancellationToken cancellationToken);
}
