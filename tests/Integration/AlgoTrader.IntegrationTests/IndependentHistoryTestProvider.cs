using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;

namespace AlgoTrader.IntegrationTests;

internal sealed class IndependentHistoryTestProvider(string name, List<string> calls, DateOnly day) : IMarketHistoryProvider
{
    public string Name => name;

    public Task<IReadOnlyList<MarketBarInput>> GetDailyBarsAsync(MarketHistoryRequest request, CancellationToken cancellationToken)
    {
        calls.Add(name);
        IReadOnlyList<MarketBarInput> rows = day >= request.From && day <= request.To
            ? [MarketIndependentProviderCollectionTests.Bar(day, name)] : [];
        return Task.FromResult(rows);
    }
}
