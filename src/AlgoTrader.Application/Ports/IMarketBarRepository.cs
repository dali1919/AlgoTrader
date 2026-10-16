using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;

namespace AlgoTrader.Application.Ports;

public interface IMarketBarRepository
{
    Task<NativeMarketObservation[]> ReadNativeObservationsAsync(string symbol, DateTimeOffset fromUtc, DateTimeOffset cutoff, string temporalMode, CancellationToken cancellationToken);
    Task<MarketBarRevision[]> ReadRevisionsAsync(string symbol, DateTimeOffset knownBy, CancellationToken cancellationToken, DateTimeOffset? earliestBar = null);
    // Returns canonical insertions plus value-changing updates; exact replays are not affected rows.
    Task<int> UpsertAsync(IReadOnlyList<MarketBarInput> bars, CancellationToken cancellationToken);
    Task<MarketBarWriteResult> UpsertWithResultAsync(IReadOnlyList<MarketBarInput> bars, CancellationToken cancellationToken);
    Task<int> InsertMissingAsync(IReadOnlyList<MarketBarInput> bars, CancellationToken cancellationToken);
    Task<int> DeleteAllAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<MarketBarInput>> ReadAsync(string symbol, DateTimeOffset from, DateTimeOffset to, int limit, CancellationToken cancellationToken);
    Task<IReadOnlyDictionary<string, HashSet<DateOnly>>> GetSessionDatesAsync(IReadOnlyList<string> symbols, DateOnly from, DateOnly to, CancellationToken cancellationToken);
    Task<IReadOnlyDictionary<string, MarketBarCoverage>> GetCoverageAsync(IReadOnlyList<string> symbols, CancellationToken cancellationToken);
}
