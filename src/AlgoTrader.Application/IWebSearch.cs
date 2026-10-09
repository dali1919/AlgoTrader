using AlgoTrader.Domain;

namespace AlgoTrader.Application;

public interface IWebSearch
{
    decimal MaximumCostUsd => 0.01m;

    Task<IReadOnlyList<WebHit>> SearchAsync(string query, int count, CancellationToken cancellationToken);
}
