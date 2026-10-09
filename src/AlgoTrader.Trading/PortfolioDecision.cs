using System;
using System.Collections.Generic;
using System.Linq;

namespace AlgoTrader.Trading;

public sealed record PortfolioDecision(DateTime AsOf, IReadOnlyDictionary<string, double> Targets, IReadOnlyList<StrategyDecision> Components, double CashWeight);
