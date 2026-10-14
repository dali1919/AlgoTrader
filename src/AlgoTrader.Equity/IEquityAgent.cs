using AlgoTrader.Domain;

namespace AlgoTrader.Equity;

public interface IEquityAgent
{
    Task<EquityResult> RunAsync(AnalysisContext context, CancellationToken cancellationToken);
}
