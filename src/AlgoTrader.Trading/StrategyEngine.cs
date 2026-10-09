using System;
using System.Collections.Generic;
using System.Linq;

namespace AlgoTrader.Trading;

// Strategies propose portfolio targets, never broker orders. All inputs must be point-in-time.
public sealed record StrategyMetadata(string Id, string Name, string Version, int MinimumHistory, bool LongOnly = true);
public sealed record StrategySignal(string Symbol, double TargetWeight, string Reason);
public sealed record StrategyDecision(string StrategyId, IReadOnlyList<StrategySignal> Targets);
public sealed record StrategySnapshot(DateTime AsOf, IReadOnlyDictionary<string, IReadOnlyList<DailyBar>> History,
    IReadOnlyDictionary<string, double>? EventRisk = null);
public interface IPortfolioStrategy
{
    StrategyMetadata Metadata { get; }
    StrategyDecision Evaluate(StrategySnapshot snapshot);
}
public sealed record StrategyAllocation(string StrategyId, double CapitalWeight, bool Enabled = true);
public sealed record StrategyEngineSettings(IReadOnlyList<StrategyAllocation> Allocations,
    double MaxAssetWeight = 1, double MaxGrossExposure = 1);
public sealed record PortfolioDecision(DateTime AsOf, IReadOnlyDictionary<string, double> Targets,
    IReadOnlyList<StrategyDecision> Components, double CashWeight);

public sealed class StrategyRegistry
{
    private readonly Dictionary<string, Func<IPortfolioStrategy>> _factories = new(StringComparer.OrdinalIgnoreCase);
    public void Register(string id, Func<IPortfolioStrategy> factory)
    {
        if (string.IsNullOrWhiteSpace(id) || factory is null || !_factories.TryAdd(id, factory))
            throw new ArgumentException("Invalid or duplicate strategy id", nameof(id));
        if (!string.Equals(factory().Metadata.Id, id, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Factory metadata id mismatch", nameof(factory));
    }
    public IPortfolioStrategy Create(string id) => _factories.TryGetValue(id, out var factory)
        ? factory() : throw new KeyNotFoundException($"Unknown strategy: {id}");
    public IReadOnlyList<StrategyMetadata> List() => _factories.Values.Select(x => x().Metadata)
        .OrderBy(x => x.Id, StringComparer.Ordinal).ToArray();
    public static StrategyRegistry BuiltIn()
    {
        var r = new StrategyRegistry();
        r.Register("momentum", () => new PortfolioMomentum());
        r.Register("sma", () => new PortfolioSma());
        r.Register("event-defensive", () => new EventDefensiveLong());
        return r;
    }
}

public sealed class PortfolioMomentum(int lookback = 63) : IPortfolioStrategy
{
    public StrategyMetadata Metadata => new("momentum", "Cross-sectional momentum", "1.0", lookback + 1);
    public StrategyDecision Evaluate(StrategySnapshot snapshot)
    {
        if (lookback < 1) throw new ArgumentOutOfRangeException(nameof(lookback));
        var scores = snapshot.History.Where(kv => kv.Value.Count > lookback)
            .Select(kv => (kv.Key, Score: kv.Value[^1].Close / kv.Value[^(lookback + 1)].Close - 1))
            .Where(x => x.Score > 0).OrderByDescending(x => x.Score).ThenBy(x => x.Key, StringComparer.Ordinal).ToArray();
        if (scores.Length == 0) return new(Metadata.Id, Array.Empty<StrategySignal>());
        return new(Metadata.Id, scores.Select(x => new StrategySignal(x.Key, 1.0 / scores.Length, "Positive trailing momentum")).ToArray());
    }
}

public sealed class PortfolioSma(int fast = 20, int slow = 50) : IPortfolioStrategy
{
    public StrategyMetadata Metadata => new("sma", "SMA trend filter", "1.0", slow);
    public StrategyDecision Evaluate(StrategySnapshot snapshot)
    {
        if (fast < 1 || slow <= fast) throw new ArgumentException("Expected 0 < fast < slow");
        var selected = snapshot.History.Where(kv => kv.Value.Count >= slow &&
            kv.Value.TakeLast(fast).Average(x => x.Close) > kv.Value.TakeLast(slow).Average(x => x.Close))
            .Select(x => x.Key).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        return new(Metadata.Id, selected.Select(x => new StrategySignal(x, 1.0 / selected.Length, "Fast SMA above slow SMA")).ToArray());
    }
}

public sealed class EventDefensiveLong(double exitRisk = 0.70, double reentryRisk = 0.30) : IPortfolioStrategy
{
    // This is a stateless exposure rule. Risk inputs are externally calibrated probabilities [0,1].
    // Hysteresis across sessions requires a separately persisted per-strategy state machine.
    public StrategyMetadata Metadata => new("event-defensive", "Event defensive long-only", "1.0", 1);
    public StrategyDecision Evaluate(StrategySnapshot snapshot)
    {
        if (!(reentryRisk >= 0 && reentryRisk < exitRisk && exitRisk <= 1)) throw new ArgumentException("Invalid risk thresholds");
        var assets = snapshot.History.Keys.OrderBy(x => x, StringComparer.Ordinal).ToArray();
        if (assets.Length == 0) return new(Metadata.Id, Array.Empty<StrategySignal>());
        var signals = new List<StrategySignal>();
        foreach (var symbol in assets)
        {
            var risk = snapshot.EventRisk is not null && snapshot.EventRisk.TryGetValue(symbol, out var p) ? p : 0.5;
            if (!double.IsFinite(risk) || risk < 0 || risk > 1) throw new ArgumentException("Event risk must be a probability in [0,1]");
            var exposure = risk >= exitRisk ? 0 : risk <= reentryRisk ? 1 : (exitRisk - risk) / (exitRisk - reentryRisk);
            if (exposure > 0) signals.Add(new(symbol, exposure / assets.Length, $"Event risk {risk:P0}"));
        }
        return new(Metadata.Id, signals);
    }
}

public sealed class PortfolioCoordinator(StrategyRegistry registry)
{
    public PortfolioDecision Evaluate(StrategySnapshot snapshot, StrategyEngineSettings settings)
    {
        if (settings.Allocations is null || settings.Allocations.Count == 0) throw new ArgumentException("Allocations required");
        if (!double.IsFinite(settings.MaxAssetWeight) || settings.MaxAssetWeight <= 0 || settings.MaxAssetWeight > 1 ||
            !double.IsFinite(settings.MaxGrossExposure) || settings.MaxGrossExposure <= 0 || settings.MaxGrossExposure > 1)
            throw new ArgumentException("Invalid portfolio limits");
        var active = settings.Allocations.Where(x => x.Enabled).ToArray();
        if (active.GroupBy(x => x.StrategyId, StringComparer.OrdinalIgnoreCase).Any(x => x.Count() > 1))
            throw new ArgumentException("Duplicate strategy allocations");
        if (settings.Allocations.Any(x => !double.IsFinite(x.CapitalWeight) || x.CapitalWeight < 0) ||
            active.Sum(x => x.CapitalWeight) > 1 + 1e-9) throw new ArgumentException("Capital allocations must sum to <= 1");
        foreach (var bars in snapshot.History.Values)
        {
            if (bars.Any(x => x.Date > snapshot.AsOf || x.Close <= 0 || !double.IsFinite(x.Close)) ||
                bars.Zip(bars.Skip(1)).Any(x => x.First.Date >= x.Second.Date))
                throw new ArgumentException("History must be chronological and available as of snapshot time");
        }
        var combined = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var decisions = new List<StrategyDecision>();
        foreach (var allocation in active.Where(x => x.CapitalWeight > 0))
        {
            var strategy = registry.Create(allocation.StrategyId);
            var result = strategy.Evaluate(snapshot);
            var targets = result.Targets;
            if (targets.GroupBy(x => x.Symbol, StringComparer.OrdinalIgnoreCase).Any(x => x.Count() > 1) ||
                targets.Any(x => !snapshot.History.ContainsKey(x.Symbol) || !double.IsFinite(x.TargetWeight) || x.TargetWeight < 0) ||
                targets.Sum(x => x.TargetWeight) > 1 + 1e-9)
                throw new InvalidOperationException($"Invalid targets from {allocation.StrategyId}");
            decisions.Add(result);
            foreach (var target in targets)
                combined[target.Symbol] = combined.GetValueOrDefault(target.Symbol) + allocation.CapitalWeight * target.TargetWeight;
        }
        // Enforce per-asset cap first. Do not redistribute clipped weights: remainder stays cash.
        foreach (var symbol in combined.Keys.ToArray()) combined[symbol] = Math.Min(settings.MaxAssetWeight, combined[symbol]);
        var gross = combined.Values.Sum();
        if (gross > settings.MaxGrossExposure)
        {
            var scale = settings.MaxGrossExposure / gross;
            foreach (var symbol in combined.Keys.ToArray()) combined[symbol] *= scale;
        }
        var total = combined.Values.Sum();
        return new(snapshot.AsOf, combined, decisions, Math.Max(0, 1 - total));
    }
}

public sealed record MultiAssetBacktestSettings(double InitialCapital = 10000, double CommissionBps = 5,
    double SlippageBps = 5, double MaxPortfolioDrawdown = 0.30);
public sealed record PortfolioTrade(DateTime Date, string Symbol, string Side, double Quantity, double Price, double Cost);
public sealed record MultiAssetBacktestReport(double FinalEquity, double TotalReturn, double MaxDrawdown,
    IReadOnlyList<double> EquityCurve, IReadOnlyList<PortfolioTrade> Trades);
public static class MultiAssetBacktester
{
    // Aligned daily sessions only; signals at previous CLOSE and fills at next OPEN.
    public static MultiAssetBacktestReport Run(IReadOnlyDictionary<string, IReadOnlyList<DailyBar>> market,
        PortfolioCoordinator coordinator, StrategyEngineSettings strategySettings, MultiAssetBacktestSettings? settings = null,
        IReadOnlyDictionary<DateTime, IReadOnlyDictionary<string, double>>? eventRiskByDate = null)
    {
        var s = settings ?? new();
        if (market.Count == 0 || s.InitialCapital <= 0 || s.CommissionBps < 0 || s.SlippageBps < 0 ||
            s.MaxPortfolioDrawdown <= 0 || s.MaxPortfolioDrawdown > 1) throw new ArgumentException("Invalid backtest settings");
        var symbols = market.Keys.OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var count = market[symbols[0]].Count;
        if (count < 2) throw new ArgumentException("Need at least two sessions");
        var dates = market[symbols[0]].Select(x => x.Date).ToArray();
        foreach (var symbol in symbols)
        {
            var bars = market[symbol];
            if (bars.Count != count) throw new ArgumentException("All instruments must have aligned sessions");
            for (var i = 0; i < count; i++)
            {
                var b = bars[i];
                if (b.Date != dates[i] || (i > 0 && b.Date <= dates[i-1]) ||
                    !double.IsFinite(b.Open) || !double.IsFinite(b.Close) || b.Open <= 0 || b.Close <= 0 ||
                    b.High < Math.Max(b.Open,b.Close) || b.Low > Math.Min(b.Open,b.Close))
                    throw new ArgumentException("Invalid or unaligned market bars");
            }
        }
        var cash = s.InitialCapital;
        var holdings = symbols.ToDictionary(x => x, _ => 0.0, StringComparer.OrdinalIgnoreCase);
        var equity = new List<double> { cash };
        var trades = new List<PortfolioTrade>();
        var peak = cash;
        var stopped = false;
        var costRate = (s.CommissionBps + s.SlippageBps) / 10000;
        for (var t = 1; t < count; t++)
        {
            var date = dates[t];
            var prev = dates[t-1];
            var openEquity = cash + symbols.Sum(x => holdings[x] * market[x][t].Open);
            if (openEquity <= 0) throw new InvalidOperationException("Portfolio equity exhausted");
            if (1 - openEquity / peak >= s.MaxPortfolioDrawdown) stopped = true;
            IReadOnlyDictionary<string, double> weights;
            if (stopped) weights = new Dictionary<string, double>();
            else
            {
                var history = symbols.ToDictionary(x => x,
                    x => (IReadOnlyList<DailyBar>)market[x].Take(t).ToArray(), StringComparer.OrdinalIgnoreCase);
                var risks = eventRiskByDate is not null && eventRiskByDate.TryGetValue(prev, out var risk) ? risk : null;
                weights = coordinator.Evaluate(new(prev, history, risks), strategySettings).Targets;
            }
            // Sell first to release cash; buy proportionally if execution costs constrain funds.
            var changes = symbols.ToDictionary(x => x,
                x => weights.GetValueOrDefault(x) * openEquity / market[x][t].Open - holdings[x]);
            foreach (var symbol in symbols.Where(x => changes[x] < -1e-10))
            {
                var qty = Math.Min(holdings[symbol], -changes[symbol]);
                var price = market[symbol][t].Open;
                var fee = qty * price * costRate;
                cash += qty * price - fee; holdings[symbol] -= qty;
                trades.Add(new(date, symbol, "SELL", qty, price, fee));
            }
            var buys = symbols.Where(x => changes[x] > 1e-10).ToArray();
            var desiredCost = buys.Sum(x => changes[x] * market[x][t].Open * (1 + costRate));
            var scale = desiredCost <= 0 ? 0 : Math.Min(1, Math.Max(0, cash) / desiredCost);
            foreach (var symbol in buys)
            {
                var qty = changes[symbol] * scale;
                if (qty <= 1e-10) continue;
                var price = market[symbol][t].Open;
                var fee = qty * price * costRate;
                cash -= qty * price + fee; holdings[symbol] += qty;
                trades.Add(new(date, symbol, "BUY", qty, price, fee));
            }
            var closeEquity = cash + symbols.Sum(x => holdings[x] * market[x][t].Close);
            equity.Add(closeEquity); peak = Math.Max(peak, closeEquity);
            if (1 - closeEquity / peak >= s.MaxPortfolioDrawdown) stopped = true;
        }
        return new(equity[^1], equity[^1] / s.InitialCapital - 1, AlgoTrader.Quant.Statistics.MaxDrawdown(equity), equity, trades);
    }
}
