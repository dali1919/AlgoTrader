using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteNativeSourceVersionReader : INativeSourceVersionReader
{
    public SqliteNativeSourceVersionReader(string connectionString)
    {
        _ = connectionString;
    }
    public Task<NativeMacroVintage> GetMacroAsync(string versionId, CancellationToken cancellationToken) => throw new NotImplementedException("Exact source resolver RED scaffold.");
    public Task<NativeMarketObservation> GetMarketAsync(string versionId, CancellationToken cancellationToken) => throw new NotImplementedException("Exact source resolver RED scaffold.");
    public Task<CorporateReportSource> GetFilingAsync(string versionId, CancellationToken cancellationToken) => throw new NotImplementedException("Exact source resolver RED scaffold.");
    public Task<NativeNewsEvent> GetNewsEventAsync(string versionId, CancellationToken cancellationToken) => throw new NotImplementedException("Exact source resolver RED scaffold.");
    public Task<AnalysisDocumentSource> GetDocumentAsync(string versionId, CancellationToken cancellationToken) => throw new NotImplementedException("Exact source resolver RED scaffold.");
}
