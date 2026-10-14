using AlgoTrader.Domain;
namespace AlgoTrader.Equity;
public sealed class DeterministicEquityAgent(IEquityEvidenceReader reader) : IEquityAgent
{
    public async Task<EquityResult> RunAsync(AnalysisContext context, CancellationToken cancellationToken)
    {
        var inputs = await reader.ReadAsync(context, cancellationToken);
        return Compute(context, inputs);
    }
    public static EquityResult Compute(AnalysisContext context, CorporateReportSource[] inputs)
    {
        throw new NotImplementedException();
    }
}
