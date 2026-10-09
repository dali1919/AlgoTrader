using System.Globalization;
using System.Text.Json;
using AlgoTrader.Quant;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HistoricalIntelligence;

public sealed record HistoricalEvent(string Id, string Category, string Region, DateTimeOffset OccurredAt, DateTimeOffset FirstKnownAt, double Severity, double? Surprise, string SourceUrl, string Description);
