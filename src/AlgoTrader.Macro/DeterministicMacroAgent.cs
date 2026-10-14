using AlgoTrader.Domain;
namespace AlgoTrader.Macro;
public sealed class DeterministicMacroAgent(IMacroEvidenceReader reader) : IMacroAgent
{
    public async Task<MacroResult> RunAsync(AnalysisContext context, CancellationToken cancellationToken)
    {
        var inputs = await reader.ReadAsync(context, cancellationToken);
        return Compute(context, inputs);
    }
    public static MacroResult Compute(AnalysisContext context, NativeMacroVintage[] inputs)
    {
        throw new NotImplementedException();
    }
}
