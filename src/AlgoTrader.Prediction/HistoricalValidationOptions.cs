using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

public sealed record HistoricalValidationOptions(int MaxAssets = 500, int MinTraining = 30, int EmbargoDays = 7, double TransactionCostBps = 10, double PositionThreshold = 0.6, int EvaluationDays = 90);
