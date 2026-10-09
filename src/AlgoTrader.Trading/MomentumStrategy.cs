using System;
using System.Collections.Generic;
using System.Linq;
using AlgoTrader.Quant;

namespace AlgoTrader.Trading;

public sealed class MomentumStrategy(int lookback = 63, double threshold = 0) : IBarStrategy
{
    public double TargetAllocation(IReadOnlyList<DailyBar> h)
    {
        if (lookback < 1)
        {
            throw new ArgumentException("Invalid lookback");
        }

        if (h.Count <= lookback)
        {
            return 0;
        }

        return h[^1].Close / h[^(lookback + 1)].Close - 1 > threshold ? 1 : 0;
    }
}
