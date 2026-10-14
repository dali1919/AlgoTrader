using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface INewsEventReader
{
    Task<NativeNewsEvent[]> ReadEventsAsync(DateTimeOffset asOfUtc, string temporalMode, int limit, CancellationToken cancellationToken);
}
