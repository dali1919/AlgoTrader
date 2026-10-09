using AlgoTrader.Domain;

namespace AlgoTrader.Application;

public interface IBudgetGuard
{
    Task<string?> ReserveAsync(string category, decimal maximumUsd, CancellationToken cancellationToken);
    Task SettleAsync(string reservationId, decimal actualUsd, CancellationToken cancellationToken);
    Task<BudgetStatus> GetStatusAsync(CancellationToken cancellationToken);
}
