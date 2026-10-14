using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.Equity;
namespace AlgoTrader.Infrastructure;
public sealed class NativeEquityEvidenceReader(INativeSourceVersionReader reader) : IEquityEvidenceReader
{
    public Task<CorporateReportSource[]> ReadAsync(AnalysisContext context, CancellationToken cancellationToken)
    {
        _ = reader;
        throw new NotImplementedException();
    }
}
