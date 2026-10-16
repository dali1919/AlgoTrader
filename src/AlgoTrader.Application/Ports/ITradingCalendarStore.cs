using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface ITradingCalendarStore
{
    Task InitializeAsync(CancellationToken cancellationToken);
    Task SaveAsync(TradingCalendarSnapshot snapshot, CancellationToken cancellationToken);
    Task<IReadOnlyList<TradingCalendarSnapshot>> GetIntersectingAsync(string calendarId, DateOnly from, DateOnly to, CancellationToken cancellationToken);
    Task<TradingCalendarSnapshot?> GetCoveringAsync(string calendarId, DateOnly from, DateOnly to, CancellationToken cancellationToken);
}
