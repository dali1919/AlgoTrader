using AlgoTrader.Domain;

namespace AlgoTrader.Application;
public interface IBudgetGuard
{
    Task<string?> ReserveAsync(string category, decimal maximumUsd, CancellationToken ct);
    Task SettleAsync(string reservationId, decimal actualUsd, CancellationToken ct);
    Task<BudgetStatus> GetStatusAsync(CancellationToken ct);
}
