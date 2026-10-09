using System;
using System.Collections.Generic;
using System.Linq;
using AlgoTrader.Quant;

namespace AlgoTrader.Trading;

public sealed record BacktestSettings(double InitialCapital = 10000, double CommissionBps = 5, double SlippageBps = 5, double MaxPositionFraction = 1.0);
