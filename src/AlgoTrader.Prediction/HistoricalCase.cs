using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

public sealed record HistoricalCase(string Id, string Name, string Category, DateTimeOffset EventDate, DateTimeOffset EarliestEvaluation, DateTimeOffset LatestEvaluation, string SourceUrl);
