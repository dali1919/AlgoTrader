using System;
using System.Collections.Generic;
using System.Linq;

namespace AlgoTrader.Trading;

public sealed record StrategySignal(string Symbol, double TargetWeight, string Reason);
