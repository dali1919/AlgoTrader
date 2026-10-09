using System;
using System.Collections.Generic;
using System.Linq;

namespace AlgoTrader.Trading;

public sealed record StrategySnapshot(DateTime AsOf, IReadOnlyDictionary<string, IReadOnlyList<DailyBar>> History, IReadOnlyDictionary<string, double>? EventRisk = null);
