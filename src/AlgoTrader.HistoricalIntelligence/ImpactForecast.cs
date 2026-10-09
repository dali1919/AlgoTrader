using System.Globalization;
using System.Text.Json;
using AlgoTrader.Quant;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HistoricalIntelligence;

public sealed record ImpactForecast(string Symbol, int HorizonBars, double ConditionalMean, double ConditionalStdDev, double P05, double P50, double P95, int SampleSize, IReadOnlyList<AnalogMatch> Analogs);
