using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface IMarketObservationReader
{
    Task<NativeMarketObservation[]> ReadObservationsAsync(string symbol, DateTimeOffset fromUtc, DateTimeOffset asOfUtc,
        string temporalMode, CancellationToken cancellationToken);
}
