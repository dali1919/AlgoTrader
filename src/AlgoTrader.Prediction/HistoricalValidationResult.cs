using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

public sealed record HistoricalValidationResult(string Category, string DataSha256, int Instruments, int TotalDecisions, WalkForwardFold[] Folds, string[] Warnings);
