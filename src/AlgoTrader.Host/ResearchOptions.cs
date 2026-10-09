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

public sealed class ResearchOptions
{
    public string DatabasePath { get; set; } = "data/algointelligence.db";
    public string SearchProvider { get; set; } = "rss";
    public string OpenAiModel { get; set; } = "gpt-4o-mini";
    public decimal InputCostPerMillionUsd { get; set; } = 0.15m;
    public decimal OutputCostPerMillionUsd { get; set; } = 0.60m;
    public decimal MonthlyBudgetUsd { get; set; } = 20m;
    public decimal DailyBudgetUsd { get; set; } = 1m;
    public int IntervalMinutes { get; set; } = 360;
    public bool Enabled { get; set; } = false;
    public string Query { get; set; } = "Federal Reserve monetary policy inflation employment";
}
