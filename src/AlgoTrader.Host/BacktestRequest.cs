using AlgoTrader.Application;
using AlgoTrader.Domain;
using AlgoTrader.HistoricalIntelligence;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Prediction;
using AlgoTrader.Quant;
using AlgoTrader.Trading;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

public sealed record BacktestRequest(DailyBar[] Bars, string Strategy = "sma", int Fast = 20, int Slow = 50, double InitialCapital = 10000, double CommissionBps = 5, double SlippageBps = 5, double MaxPositionFraction = 0.5, double MaxDrawdownStop = 0.2);
