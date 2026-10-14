using AlgoTrader.Domain;

namespace AlgoTrader.Persistence;

public interface IAnalysisInputVerifier
{
    Task VerifyAsync(AnalysisContext context, CancellationToken cancellationToken);
}
