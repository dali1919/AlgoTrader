using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface ISecReportPersistence
{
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
    Task<CorporateReportSource[]> ReadReportsAsync(string issuerId, DateTimeOffset asOfUtc, string temporalMode, CancellationToken cancellationToken);
    Task SaveReportAsync(CorporateReportSource report, CancellationToken cancellationToken);
    // Projection, immutable text version, provenance and journal completion commit together.
    Task<string> SaveFilingAsync(DocumentArchiveInput input, SecFilingDescriptor filing, string text,
        DocumentExtractionManifest manifest, string status, CancellationToken cancellationToken);
}
