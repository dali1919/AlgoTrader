using System;
using System.Collections.Generic;
using System.Linq;

namespace AlgoTrader.Trading;

public sealed record MultiAssetBacktestReport(double FinalEquity, double TotalReturn, double MaxDrawdown, IReadOnlyList<double> EquityCurve, IReadOnlyList<PortfolioTrade> Trades);
