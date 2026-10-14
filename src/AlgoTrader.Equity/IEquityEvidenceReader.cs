using AlgoTrader.Domain;
namespace AlgoTrader.Equity;

public interface IEquityEvidenceReader
{
    Task<CorporateReportSource[]> ReadAsync(AnalysisContext context, CancellationToken cancellationToken);
}
