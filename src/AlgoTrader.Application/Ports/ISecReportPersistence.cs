using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface ISecReportPersistence : ICorporateReportReader, ICorporateReportVersionReader
{
    AlgoTrader.Persistence.IAnalysisInputVerifier InputVerifier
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
    IDocumentContentReader Content
    {
        get;
    }
    Task InitializeAsync(CancellationToken cancellationToken);
    Task SaveReportAsync(CorporateReportSource report, CancellationToken cancellationToken);
    // Projection, immutable text version, provenance and journal completion commit together.
    Task<string> SaveFilingAsync(DocumentArchiveInput input, SecFilingDescriptor filing, string text,
        DocumentExtractionManifest manifest, string status, CancellationToken cancellationToken);
}
