using System.Globalization;
using System.Text.Json;
using AlgoTrader.Quant;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HistoricalIntelligence;

public sealed record HistoricalContext(string EventId, double? Inflation, double? PolicyRate, double? Volatility, double? ExpectedProbability, string? Regime);
