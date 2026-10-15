using AlgoTrader.Domain;
using AlgoTrader.Persistence;

namespace AlgoTrader.IntegrationTests;

public sealed class CanonicalInputVerifier(IAnalysisInputVerifier inner) : IAnalysisInputVerifier
{
    public int Calls { get; private set; }
    public int InputCount { get; private set; }

    public Task VerifyAsync(AnalysisContext context, CancellationToken cancellationToken)
    {
        context = AnalysisContractIntegrity.Canonicalize(context);
        Calls++;
        InputCount = context.Inputs.Length;
        return inner.VerifyAsync(context, cancellationToken);
    }
}
