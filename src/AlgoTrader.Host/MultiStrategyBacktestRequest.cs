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

public sealed record MultiStrategyBacktestRequest(Dictionary<string, IReadOnlyList<DailyBar>> Market, StrategyEngineSettings StrategySettings, MultiAssetBacktestSettings? BacktestSettings = null, Dictionary<DateTime, IReadOnlyDictionary<string, double>>? EventRiskByDate = null);
