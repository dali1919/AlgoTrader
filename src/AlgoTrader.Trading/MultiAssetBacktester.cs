using System;
using System.Collections.Generic;
using System.Linq;

namespace AlgoTrader.Trading;

public static class MultiAssetBacktester
{
    // Aligned daily sessions only; signals at previous CLOSE and fills at next OPEN.
    public static MultiAssetBacktestReport Run(IReadOnlyDictionary<string, IReadOnlyList<DailyBar>> market, PortfolioCoordinator coordinator, StrategyEngineSettings strategySettings, MultiAssetBacktestSettings? settings = null, IReadOnlyDictionary<DateTime, IReadOnlyDictionary<string, double>>? eventRiskByDate = null)
    {
        var s = settings ?? new();
        if (market.Count == 0 || s.InitialCapital <= 0 || s.CommissionBps < 0 || s.SlippageBps < 0 || s.MaxPortfolioDrawdown <= 0 || s.MaxPortfolioDrawdown > 1)
        {
            throw new ArgumentException("Invalid backtest settings");
        }

        var symbols = market.Keys.OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var count = market[symbols[0]].Count;
        if (count < 2)
        {
            throw new ArgumentException("Need at least two sessions");
        }

        var dates = market[symbols[0]].Select(x => x.Date).ToArray();
        foreach (var symbol in symbols)
        {
            var bars = market[symbol];
            if (bars.Count != count)
            {
                throw new ArgumentException("All instruments must have aligned sessions");
            }

            for (var i = 0; i < count; i++)
            {
                var b = bars[i];
                if (b.Date != dates[i] || (i > 0 && b.Date <= dates[i - 1]) || !double.IsFinite(b.Open) || !double.IsFinite(b.Close) || b.Open <= 0 || b.Close <= 0 || b.High < Math.Max(b.Open, b.Close) || b.Low > Math.Min(b.Open, b.Close))
                {
                    throw new ArgumentException("Invalid or unaligned market bars");
                }
            }
        }

        var cash = s.InitialCapital;
        var holdings = symbols.ToDictionary(x => x, _ => 0.0, StringComparer.OrdinalIgnoreCase);
        var equity = new List<double>
        {
            cash
        };
        var trades = new List<PortfolioTrade>();
        var peak = cash;
        var stopped = false;
        var costRate = (s.CommissionBps + s.SlippageBps) / 10000;
        for (var t = 1; t < count; t++)
        {
            var date = dates[t];
            var prev = dates[t - 1];
            var openEquity = cash + symbols.Sum(x => holdings[x] * market[x][t].Open);
            if (openEquity <= 0)
            {
                throw new InvalidOperationException("Portfolio equity exhausted");
            }

            if (1 - openEquity / peak >= s.MaxPortfolioDrawdown)
            {
                stopped = true;
            }

            IReadOnlyDictionary<string, double> weights;
            if (stopped)
            {
                weights = new Dictionary<string, double>();
            }
            else
            {
                var history = symbols.ToDictionary(x => x, x => (IReadOnlyList<DailyBar>)market[x].Take(t).ToArray(), StringComparer.OrdinalIgnoreCase);
                var risks = eventRiskByDate is not null && eventRiskByDate.TryGetValue(prev, out var risk) ? risk : null;
                weights = coordinator.Evaluate(new(prev, history, risks), strategySettings).Targets;
            }

            // Sell first to release cash; buy proportionally if execution costs constrain funds.
            var changes = symbols.ToDictionary(x => x, x => weights.GetValueOrDefault(x) * openEquity / market[x][t].Open - holdings[x]);
            foreach (var symbol in symbols.Where(x => changes[x] < -1e-10))
            {
                var qty = Math.Min(holdings[symbol], -changes[symbol]);
                var price = market[symbol][t].Open;
                var fee = qty * price * costRate;
                cash += qty * price - fee;
                holdings[symbol] -= qty;
                trades.Add(new(date, symbol, "SELL", qty, price, fee));
            }

            var buys = symbols.Where(x => changes[x] > 1e-10).ToArray();
            var desiredCost = buys.Sum(x => changes[x] * market[x][t].Open * (1 + costRate));
            var scale = desiredCost <= 0 ? 0 : Math.Min(1, Math.Max(0, cash) / desiredCost);
            foreach (var symbol in buys)
            {
                var qty = changes[symbol] * scale;
                if (qty <= 1e-10)
                {
                    continue;
                }

                var price = market[symbol][t].Open;
                var fee = qty * price * costRate;
                cash -= qty * price + fee;
                holdings[symbol] += qty;
                trades.Add(new(date, symbol, "BUY", qty, price, fee));
            }

            var closeEquity = cash + symbols.Sum(x => holdings[x] * market[x][t].Close);
            equity.Add(closeEquity);
            peak = Math.Max(peak, closeEquity);
            if (1 - closeEquity / peak >= s.MaxPortfolioDrawdown)
            {
                stopped = true;
            }
        }

        return new(equity[^1], equity[^1] / s.InitialCapital - 1, AlgoTrader.Quant.Statistics.MaxDrawdown(equity), equity, trades);
    }
}
