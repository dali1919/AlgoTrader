using System;
using System.Collections.Generic;
using System.Linq;

namespace AlgoTrader.Trading;

public sealed record StrategyDecision(string StrategyId, IReadOnlyList<StrategySignal> Targets);
