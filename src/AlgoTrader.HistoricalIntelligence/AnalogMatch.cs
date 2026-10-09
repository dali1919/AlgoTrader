using System.Globalization;
using System.Text.Json;
using AlgoTrader.Quant;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HistoricalIntelligence;

public sealed record AnalogMatch(string EventId, double Distance, double Weight, HistoricalEvent Event);
