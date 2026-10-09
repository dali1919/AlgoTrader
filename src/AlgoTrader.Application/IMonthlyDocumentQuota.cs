namespace AlgoTrader.Application;

public interface IMonthlyDocumentQuota
{
    Task InitializeAsync(CancellationToken cancellationToken);
    Task<bool> TryReserveAsync(CancellationToken cancellationToken);
    Task<int> GetUsedAsync(CancellationToken cancellationToken);
}
