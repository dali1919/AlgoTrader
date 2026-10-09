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

public sealed record ForecastRequest(string Symbol, string Category, int HorizonBars, DateTimeOffset AsOf, HistoricalContext Target, EventImpact[] HistoricalImpacts, int MaxAnalogs = 20);
