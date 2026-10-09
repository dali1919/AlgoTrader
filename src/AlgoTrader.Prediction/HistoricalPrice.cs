using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

public sealed record HistoricalPrice(string Symbol, DateTimeOffset Date, double AdjustedClose);
