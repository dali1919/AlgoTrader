using AlgoTrader.Domain;

namespace AlgoTrader.Macro;

public interface IMacroAgent
{
    Task<MacroResult> RunAsync(AnalysisContext context, CancellationToken cancellationToken);
}
