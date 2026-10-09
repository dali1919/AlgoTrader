using System;
using System.Collections.Generic;
using System.Linq;

namespace AlgoTrader.Trading;

public sealed record MultiAssetBacktestSettings(double InitialCapital = 10000, double CommissionBps = 5, double SlippageBps = 5, double MaxPortfolioDrawdown = 0.30);
