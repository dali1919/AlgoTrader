using System;
using System.Collections.Generic;
using System.Linq;

namespace AlgoTrader.Trading;

// Strategies propose portfolio targets, never broker orders. All inputs must be point-in-time.
public sealed record StrategyMetadata(string Id, string Name, string Version, int MinimumHistory, bool LongOnly = true);
