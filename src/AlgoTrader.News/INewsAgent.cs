using AlgoTrader.Domain;

namespace AlgoTrader.News;

public interface INewsAgent
{
    Task<NewsResult> RunAsync(AnalysisContext context, CancellationToken cancellationToken);
}
