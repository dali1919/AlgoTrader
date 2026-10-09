using System;
using System.Collections.Generic;
using System.Linq;

namespace AlgoTrader.Trading;

public sealed class PortfolioCoordinator(StrategyRegistry registry)
{
    public PortfolioDecision Evaluate(StrategySnapshot snapshot, StrategyEngineSettings settings)
    {
        if (settings.Allocations is null || settings.Allocations.Count == 0)
        {
            throw new ArgumentException("Allocations required");
        }

        if (!double.IsFinite(settings.MaxAssetWeight) || settings.MaxAssetWeight <= 0 || settings.MaxAssetWeight > 1 || !double.IsFinite(settings.MaxGrossExposure) || settings.MaxGrossExposure <= 0 || settings.MaxGrossExposure > 1)
        {
            throw new ArgumentException("Invalid portfolio limits");
        }

        var active = settings.Allocations.Where(x => x.Enabled).ToArray();
        if (active.GroupBy(x => x.StrategyId, StringComparer.OrdinalIgnoreCase).Any(x => x.Count() > 1))
        {
            throw new ArgumentException("Duplicate strategy allocations");
        }

        if (settings.Allocations.Any(x => !double.IsFinite(x.CapitalWeight) || x.CapitalWeight < 0) || active.Sum(x => x.CapitalWeight) > 1 + 1e-9)
        {
            throw new ArgumentException("Capital allocations must sum to <= 1");
        }

        foreach (var bars in snapshot.History.Values)
        {
            if (bars.Any(x => x.Date > snapshot.AsOf || x.Close <= 0 || !double.IsFinite(x.Close)) || bars.Zip(bars.Skip(1)).Any(x => x.First.Date >= x.Second.Date))
            {
                throw new ArgumentException("History must be chronological and available as of snapshot time");
            }
        }

        var combined = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var decisions = new List<StrategyDecision>();
        foreach (var allocation in active.Where(x => x.CapitalWeight > 0))
        {
            var strategy = registry.Create(allocation.StrategyId);
            var result = strategy.Evaluate(snapshot);
            var targets = result.Targets;
            if (targets.GroupBy(x => x.Symbol, StringComparer.OrdinalIgnoreCase).Any(x => x.Count() > 1) || targets.Any(x => !snapshot.History.ContainsKey(x.Symbol) || !double.IsFinite(x.TargetWeight) || x.TargetWeight < 0) || targets.Sum(x => x.TargetWeight) > 1 + 1e-9)
            {
                throw new InvalidOperationException($"Invalid targets from {allocation.StrategyId}");
            }

            decisions.Add(result);
            foreach (var target in targets)
            {
                combined[target.Symbol] = combined.GetValueOrDefault(target.Symbol) + allocation.CapitalWeight * target.TargetWeight;
            }
        }

        // Enforce per-asset cap first. Do not redistribute clipped weights: remainder stays cash.
        foreach (var symbol in combined.Keys.ToArray())
        {
            combined[symbol] = Math.Min(settings.MaxAssetWeight, combined[symbol]);
        }

        var gross = combined.Values.Sum();
        if (gross > settings.MaxGrossExposure)
        {
            var scale = settings.MaxGrossExposure / gross;
            foreach (var symbol in combined.Keys.ToArray())
            {
                combined[symbol] *= scale;
            }
        }

        var total = combined.Values.Sum();
        return new(snapshot.AsOf, combined, decisions, Math.Max(0, 1 - total));
    }
}
