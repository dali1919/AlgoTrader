using System.Globalization;
using System.Text.Json;
using AlgoTrader.Quant;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HistoricalIntelligence;

public sealed record EventImpact(string EventId, string Symbol, int HorizonBars, double ActualReturn, double BenchmarkReturn, double AbnormalReturn, DateTimeOffset From, DateTimeOffset To);
