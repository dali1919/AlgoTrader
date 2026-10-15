using AlgoTrader.HistoricalIntelligence;

namespace AlgoTrader.Application.Ports;

public interface IHistoricalStore
{
    Task InitializeAsync(CancellationToken cancellationToken = default);

    Task UpsertEventAsync(
        HistoricalEvent historicalEvent,
        CancellationToken cancellationToken = default);

    Task UpsertBarsAsync(
        IEnumerable<HistoricalBar> bars,
        CancellationToken cancellationToken = default);

    Task<int> InsertMissingBarsAsync(
        IEnumerable<HistoricalBar> bars,
        CancellationToken cancellationToken = default);

    Task<int> QuarantineBarsAsync(IEnumerable<HistoricalBar> bars, string reason, CancellationToken cancellationToken = default);

    Task<int> DeleteAllBarsAsync(CancellationToken cancellationToken = default);

    Task UpsertContextAsync(
        HistoricalContext context,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<HistoricalEvent>> EventsAsync(
        DateTimeOffset asOf,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<HistoricalBar>> BarsAsync(
        string symbol,
        DateTimeOffset asOf,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<(HistoricalEvent Event, HistoricalContext Context)>> AnalogsAsync(
        DateTimeOffset asOf,
        string category,
        CancellationToken cancellationToken = default);
}
