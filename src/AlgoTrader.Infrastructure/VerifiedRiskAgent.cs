using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.Risk;

namespace AlgoTrader.Infrastructure;

public sealed class VerifiedRiskAgent(INativeSourceVersionReader sources, IInputSnapshotStore snapshots, IAgentContractStore results, RiskCalculationOptions options, SqliteRiskFeatureStore features) : IRiskAgent
{
    public Task<RiskResult> RunAsync(AnalysisContext context, CancellationToken cancellationToken)
    {
        _ = sources;
        _ = snapshots;
        _ = results;
        _ = options;
        _ = features;
        throw new NotSupportedException("RED: verified risk workflow not implemented.");
    }
}
