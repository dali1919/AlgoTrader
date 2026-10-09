using System;
using System.Collections.Generic;
using System.Linq;
using AlgoTrader.Quant;

namespace AlgoTrader.Trading;

public sealed record BacktestReport(double FinalEquity, double TotalReturn, double AnnualizedReturn, double AnnualizedVolatility, double Sharpe, double MaxDrawdown, IReadOnlyList<double> EquityCurve, IReadOnlyList<Trade> Trades);
