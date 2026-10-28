using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;

namespace AlgoTrader.IntegrationTests;

internal sealed class NativeTechnicalHistoryProvider : IMarketHistoryProvider
{
    public string Name => "Synthetic";
    public int Calls { get; private set; }

    public Task<IReadOnlyList<MarketBarInput>> GetDailyBarsAsync(MarketHistoryRequest request, CancellationToken cancellationToken)
    {
        Calls++;
        var first = new DateOnly(2020, 1, 1);
        var last = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1));
        var bars = new List<MarketBarInput>();
        var index = 0;
        for (var date = first; date <= last; date = date.AddDays(1))
        {
            if (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            {
                continue;
            }
            var close = 100 * Math.Exp(.0001 * index + .7 * Math.Sin(index / 18.0) + .2 * Math.Sin(index / 5.0));
            var open = close * (1 + .01 * Math.Sin(index));
            if (date >= request.From && date <= request.To)
            {
                bars.Add(new("QA", new(date.ToDateTime(new TimeOnly(23, 0)), TimeSpan.Zero), open,
                    Math.Max(open, close) * 1.01, Math.Min(open, close) * .99, close, 1000, Name,
                    Adjustment: "SplitAdjusted", CloseConvention: "ExchangeEndOfDay"));
            }
            index++;
        }
        return Task.FromResult<IReadOnlyList<MarketBarInput>>(bars);
    }
}
