using System;
using System.Collections.Generic;
using System.Linq;
using AlgoTrader.Quant;

namespace AlgoTrader.Trading;

public sealed class MovingAverageCross(int fast = 20, int slow = 50) : IBarStrategy
{
    public double TargetAllocation(IReadOnlyList<DailyBar> h)
    {
        if (fast <= 0 || slow <= fast)
        {
            throw new ArgumentException("fast must be < slow");
        }

        if (h.Count < slow)
        {
            return 0;
        }

        double a = h.Skip(h.Count - fast).Average(x => x.Close), b = h.Skip(h.Count - slow).Average(x => x.Close);
        return a > b ? 1 : 0;
    }
}
