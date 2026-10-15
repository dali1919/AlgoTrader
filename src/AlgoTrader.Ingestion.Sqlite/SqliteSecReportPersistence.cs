using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteSecReportPersistence(string connection, DocumentTextStorageOptions? textOptions = null,
    AlgoTrader.Persistence.Equity.ICorporateReportStore? reports = null) : ISecReportPersistence
{
    private readonly AlgoTrader.Persistence.Equity.ICorporateReportStore _reports = reports ?? new SqliteCorporateReportStore(connection);
    public AlgoTrader.Persistence.IAnalysisInputVerifier InputVerifier { get; } = new SqliteAnalysisInputVerifier(connection);
    public IDocumentIngestionStore Ingestion { get; } = new SqliteDocumentIngestionStore(connection);
    public IDocumentProvenanceStore Provenance { get; } = new SqliteDocumentProvenanceStore(connection);
    public IDocumentContentReader Content { get; } = new VerifiedDocumentContentReader(connection, textOptions?.Storage);

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await new SqliteDocumentCollectionStore(connection, textOptions, initializeNewsSources: false).InitializeAsync(cancellationToken);
        await _reports.InitializeAsync(cancellationToken);
    }

    public Task<CorporateReportSource> GetFilingAsync(string versionId, CancellationToken cancellationToken) =>
        _reports.GetFilingAsync(versionId, cancellationToken);
    public Task<CorporateReportSource[]> ReadReportsAsync(string issuerId, DateTimeOffset asOfUtc, string temporalMode, CancellationToken cancellationToken) =>
        _reports.ReadReportsAsync(issuerId, asOfUtc, temporalMode, cancellationToken);
    public Task SaveReportAsync(CorporateReportSource report, CancellationToken cancellationToken) => _reports.SaveAsync(report, cancellationToken);
    public Task<string> SaveFilingAsync(DocumentArchiveInput input, SecFilingDescriptor filing, string text,
        DocumentExtractionManifest manifest, string status, CancellationToken cancellationToken) =>
        OfficialFilingDocumentWriter.SaveAsync(connection, input, filing, text, manifest, status, cancellationToken, textOptions);
}
