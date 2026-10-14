using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface INativeSourceVersionReader
{
    Task<NativeMacroVintage> GetMacroAsync(string versionId, CancellationToken cancellationToken);
    Task<NativeMarketObservation> GetMarketAsync(string versionId, CancellationToken cancellationToken);
    Task<CorporateReportSource> GetFilingAsync(string versionId, CancellationToken cancellationToken);
    Task<NativeNewsEvent> GetNewsEventAsync(string versionId, CancellationToken cancellationToken);
    Task<AnalysisDocumentSource> GetDocumentAsync(string versionId, CancellationToken cancellationToken);
}
