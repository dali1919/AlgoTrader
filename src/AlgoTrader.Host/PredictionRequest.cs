using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using AlgoTrader.HistoricalIntelligence;
using AlgoTrader.Infrastructure;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HostV6;

public sealed record PredictionRequest(string Symbol, string BenchmarkSymbol, string EventCategory, int HorizonBars = 5, int MinimumSamples = 5, DateTimeOffset? AsOf = null);
