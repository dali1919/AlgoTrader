using System;
using System.Collections.Generic;
using System.Linq;

namespace AlgoTrader.Trading;

public sealed class EventDefensiveLong(double exitRisk = 0.70, double reentryRisk = 0.30) : IPortfolioStrategy
{
    // This is a stateless exposure rule. Risk inputs are externally calibrated probabilities [0,1].
    // Hysteresis across sessions requires a separately persisted per-strategy state machine.
    public StrategyMetadata Metadata => new("event-defensive", "Event defensive long-only", "1.0", 1);

    public StrategyDecision Evaluate(StrategySnapshot snapshot)
    {
        if (!(reentryRisk >= 0 && reentryRisk < exitRisk && exitRisk <= 1))
        {
            throw new ArgumentException("Invalid risk thresholds");
        }

        var assets = snapshot.History.Keys.OrderBy(x => x, StringComparer.Ordinal).ToArray();
        if (assets.Length == 0)
        {
            return new(Metadata.Id, Array.Empty<StrategySignal>());
        }

        var signals = new List<StrategySignal>();
        foreach (var symbol in assets)
        {
            var risk = snapshot.EventRisk is not null && snapshot.EventRisk.TryGetValue(symbol, out var p) ? p : 0.5;
            if (!double.IsFinite(risk) || risk < 0 || risk > 1)
            {
                throw new ArgumentException("Event risk must be a probability in [0,1]");
            }

            var exposure = risk >= exitRisk ? 0 : risk <= reentryRisk ? 1 : (exitRisk - risk) / (exitRisk - reentryRisk);
            if (exposure > 0)
            {
                signals.Add(new(symbol, exposure / assets.Length, $"Event risk {risk:P0}"));
            }
        }

        return new(Metadata.Id, signals);
    }
}
