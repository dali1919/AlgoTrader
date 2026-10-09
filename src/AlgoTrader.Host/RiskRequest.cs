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

public sealed record RiskRequest(double[] DailyReturns, double Confidence = 0.95, double AnnualRiskFreeRate = 0);
