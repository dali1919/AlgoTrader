using AlgoTrader.Domain;

namespace AlgoTrader.Risk;

public interface IRiskAgent
{
    Task<RiskResult> RunAsync(AnalysisContext context, CancellationToken cancellationToken);
}
