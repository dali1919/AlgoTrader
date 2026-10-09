using System;
using System.Collections.Generic;
using System.Linq;

namespace AlgoTrader.Trading;

public sealed record StrategyEngineSettings(IReadOnlyList<StrategyAllocation> Allocations, double MaxAssetWeight = 1, double MaxGrossExposure = 1);
