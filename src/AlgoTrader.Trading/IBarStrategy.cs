using System;
using System.Collections.Generic;
using System.Linq;
using AlgoTrader.Quant;

namespace AlgoTrader.Trading;

public interface IBarStrategy
{
    double TargetAllocation(IReadOnlyList<DailyBar> history);
}
