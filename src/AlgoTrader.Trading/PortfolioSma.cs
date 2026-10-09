using System;
using System.Collections.Generic;
using System.Linq;

namespace AlgoTrader.Trading;

public sealed class PortfolioSma(int fast = 20, int slow = 50) : IPortfolioStrategy
{
    public StrategyMetadata Metadata => new("sma", "SMA trend filter", "1.0", slow);

    public StrategyDecision Evaluate(StrategySnapshot snapshot)
    {
        if (fast < 1 || slow <= fast)
        {
            throw new ArgumentException("Expected 0 < fast < slow");
        }

        var selected = snapshot.History.Where(kv => kv.Value.Count >= slow && kv.Value.TakeLast(fast).Average(x => x.Close) > kv.Value.TakeLast(slow).Average(x => x.Close)).Select(x => x.Key).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        return new(Metadata.Id, selected.Select(x => new StrategySignal(x, 1.0 / selected.Length, "Fast SMA above slow SMA")).ToArray());
    }
}
