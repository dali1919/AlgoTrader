using System;
using System.Collections.Generic;
using System.Linq;

namespace AlgoTrader.Trading;

public sealed class PortfolioMomentum(int lookback = 63) : IPortfolioStrategy
{
    public StrategyMetadata Metadata => new("momentum", "Cross-sectional momentum", "1.0", lookback + 1);

    public StrategyDecision Evaluate(StrategySnapshot snapshot)
    {
        if (lookback < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(lookback));
        }

        var scores = snapshot.History.Where(kv => kv.Value.Count > lookback).Select(kv => (kv.Key, Score: kv.Value[^1].Close / kv.Value[^(lookback + 1)].Close - 1)).Where(x => x.Score > 0).OrderByDescending(x => x.Score).ThenBy(x => x.Key, StringComparer.Ordinal).ToArray();
        if (scores.Length == 0)
        {
            return new(Metadata.Id, Array.Empty<StrategySignal>());
        }

        return new(Metadata.Id, scores.Select(x => new StrategySignal(x.Key, 1.0 / scores.Length, "Positive trailing momentum")).ToArray());
    }
}
