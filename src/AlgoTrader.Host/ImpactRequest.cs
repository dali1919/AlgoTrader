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

public sealed record ImpactRequest(HistoricalEvent Event, HistoricalBar[] AssetBars, HistoricalBar[] BenchmarkBars, int[] Horizons, double Alpha = 0, double Beta = 1);
