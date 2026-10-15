using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.IntegrationTests;

public sealed class ObservedSecReportPersistence(ISecReportPersistence inner) : ISecReportPersistence
{
    public int FilingWrites { get; private set; }
    public int ReportWrites { get; private set; }
    public AlgoTrader.Persistence.IAnalysisInputVerifier InputVerifier => inner.InputVerifier;
    public IDocumentIngestionStore Ingestion => inner.Ingestion;
    public IDocumentProvenanceStore Provenance => inner.Provenance;
    public IDocumentContentReader Content => inner.Content;
    public Task InitializeAsync(CancellationToken cancellationToken) => inner.InitializeAsync(cancellationToken);
    public Task<CorporateReportSource> GetFilingAsync(string versionId, CancellationToken cancellationToken) => inner.GetFilingAsync(versionId, cancellationToken);
    public Task<CorporateReportSource[]> ReadReportsAsync(string issuerId, DateTimeOffset asOfUtc, string temporalMode, CancellationToken cancellationToken) =>
        inner.ReadReportsAsync(issuerId, asOfUtc, temporalMode, cancellationToken);
    public Task SaveReportAsync(CorporateReportSource report, CancellationToken cancellationToken)
    {
        ReportWrites++;
        return inner.SaveReportAsync(report, cancellationToken);
    }
    public Task<string> SaveFilingAsync(DocumentArchiveInput input, SecFilingDescriptor filing, string text,
        DocumentExtractionManifest manifest, string status, CancellationToken cancellationToken)
    {
        FilingWrites++;
        return inner.SaveFilingAsync(input, filing, text, manifest, status, cancellationToken);
    }
}
