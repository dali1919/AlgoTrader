using System;
using System.Collections.Generic;
using System.Linq;

namespace AlgoTrader.Trading;

public sealed record StrategyAllocation(string StrategyId, double CapitalWeight, bool Enabled = true);
