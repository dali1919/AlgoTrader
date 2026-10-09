namespace AlgoTrader.Prediction;

// Daily close execution strictly after signal availability. Prices must be in one base currency,
// adjusted consistently for corporate actions. No index-to-ETF price substitution is inferred.
public static class ResearchPortfolioBacktester
{
    public static PortfolioComparison Run(MarketObservation[] observations, WalkForwardPoint[] forecasts, PortfolioSettings? options = null)
    {
        var cfg = options ?? new();
        if (!new[]
        {
            cfg.InitialCash,
            cfg.FeeBps,
            cfg.SlippageBps,
            cfg.ExitProbability,
            cfg.ReentryProbability,
            cfg.MaximumWeight
        }.All(double.IsFinite) || cfg.InitialCash <= 0 || cfg.FeeBps < 0 || cfg.SlippageBps < 0 || cfg.FeeBps + cfg.SlippageBps > 1000 || cfg.ReentryProbability < 0 || cfg.ExitProbability > 1 || cfg.ReentryProbability >= cfg.ExitProbability || cfg.MaximumSignalAgeDays < 1 || cfg.MaximumWeight is <= 0 or > 1)
        {
            throw new ArgumentException("Invalid portfolio settings");
        }

        if (observations.Length == 0 || observations.Any(p => !double.IsFinite(p.AdjustedClose) || p.AdjustedClose <= 0) || observations.GroupBy(p => (p.Symbol, p.At)).Any(g => g.Count() > 1))
        {
            throw new ArgumentException("Invalid or duplicate prices");
        }

        var series = observations.GroupBy(p => p.Symbol, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.OrderBy(p => p.At).ToArray(), StringComparer.Ordinal);
        if (forecasts.Any(f => !series.ContainsKey(f.Symbol) || !double.IsFinite(f.Probability) || f.Probability is < 0 or > 1 || f.ModelCutoff > f.AsOf) || forecasts.GroupBy(f => (f.Symbol, f.AsOf)).Any(g => g.Count() > 1))
        {
            throw new ArgumentException("Invalid or duplicate forecasts");
        }

        var dates = observations.GroupBy(p => p.At).Where(g => g.Count() == series.Count).Select(g => g.Key).Order().ToArray();
        if (dates.Length < 2)
        {
            throw new ArgumentException("At least two common sessions required; missing prices are not silently forward-filled");
        }

        var prices = observations.ToDictionary(p => (p.Symbol, p.At), p => p.AdjustedClose);
        var weight = Math.Min(cfg.MaximumWeight, 1d / series.Count);
        var rate = (cfg.FeeBps + cfg.SlippageBps) / 10000;
        PortfolioResult Simulate(string mode)
        {
            var units = series.Keys.ToDictionary(s => s, _ => 0d);
            var riskOff = series.Keys.ToDictionary(s => s, _ => false);
            var fills = new List<PortfolioFill>();
            var curve = new List<PortfolioPoint>();
            double cash = cfg.InitialCash, peak = cfg.InitialCash;
            foreach (var date in dates)
            {
                double equity = cash + units.Sum(kv => kv.Value * prices[(kv.Key, date)]);
                var targets = new Dictionary<string, double>();
                foreach (var symbol in series.Keys.Order(StringComparer.Ordinal))
                {
                    bool invest = true;
                    if (mode == "risk-managed")
                    {
                        var f = forecasts.Where(f => f.Symbol == symbol && f.AsOf < date).MaxBy(f => f.AsOf);
                        if (f is null || date - f.AsOf > TimeSpan.FromDays(cfg.MaximumSignalAgeDays))
                        {
                            invest = false;
                        }
                        else
                        {
                            if (f.Probability >= cfg.ExitProbability)
                            {
                                riskOff[symbol] = true;
                            }
                            else if (f.Probability <= cfg.ReentryProbability)
                            {
                                riskOff[symbol] = false;
                            }

                            invest = !riskOff[symbol];
                        }
                    }

                    if (mode == "momentum")
                    {
                        var past = series[symbol].Where(p => p.At < date).TakeLast(20).ToArray();
                        invest = past.Length == 20 && past[^1].AdjustedClose > past.Average(p => p.AdjustedClose);
                    }

                    // Equal initial allocation, then only exit/re-enter: no hidden daily rebalancing churn.
                    targets[symbol] = invest ? (units[symbol] > 0 ? units[symbol] : equity * weight / (prices[(symbol, date)] * (1 + rate))) : 0;
                }

                foreach (var symbol in series.Keys.Order(StringComparer.Ordinal))
                {
                    if (targets[symbol] < units[symbol])
                    {
                        Trade(symbol, targets[symbol] - units[symbol], date);
                    }
                }

                foreach (var symbol in series.Keys.Order(StringComparer.Ordinal))
                {
                    if (targets[symbol] > units[symbol])
                    {
                        Trade(symbol, Math.Min(targets[symbol] - units[symbol], Math.Max(0, cash) / (prices[(symbol, date)] * (1 + rate))), date);
                    }
                }

                equity = cash + units.Sum(kv => kv.Value * prices[(kv.Key, date)]);
                peak = Math.Max(peak, equity);
                curve.Add(new(date, equity, cash, equity / peak - 1));
            }

            void Trade(string symbol, double quantity, DateTimeOffset date)
            {
                if (Math.Abs(quantity) < 1e-10)
                {
                    return;
                }

                var price = prices[(symbol, date)];
                var cost = Math.Abs(quantity) * price * rate;
                cash -= quantity * price + cost;
                units[symbol] += quantity;
                fills.Add(new(symbol, date, quantity, price, cost));
            }

            return new(mode, curve.ToArray(), fills.ToArray(), curve[^1].Equity / cfg.InitialCash - 1, -curve.Min(p => p.Drawdown), fills.Sum(f => f.Cost), ["Research simulation: fractional units, daily close fills after signals; no tax, spread dynamics or market impact model.", "Only common sessions are used. Supply actual tradable instruments in one base currency with consistent adjustments.", "MaximumWeight caps new allocations, not subsequent price drift. Terminal holdings are marked to market without liquidation."]);
        }

        return new(Simulate("risk-managed"), Simulate("buy-and-hold"), Simulate("momentum"));
    }
}
