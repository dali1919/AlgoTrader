using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.Macro;
using AlgoTrader.Equity;
namespace AlgoTrader.Infrastructure;
public sealed class MacroEquityAnalysisRunner(IInputSnapshotStore snapshots, IAgentContractStore results,
    IMacroAgent macro, IEquityAgent equity, MacroEquityExecutionOptions options)
{
    public Task<AgentResultEnvelope> RunAsync(string agent, AnalysisContext context, CancellationToken cancellationToken)
    {
        _ = snapshots;
        _ = results;
        _ = macro;
        _ = equity;
        _ = options;
        throw new NotImplementedException();
    }
}
