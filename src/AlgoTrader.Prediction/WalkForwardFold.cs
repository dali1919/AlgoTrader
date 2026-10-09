using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

public sealed record WalkForwardFold(DateTimeOffset Cutoff, DateTimeOffset EvaluationStart, DateTimeOffset EvaluationEnd, int TrainingCount, int TestCount, double Brier, double BaselineBrier, double LogLoss, double StrategyReturn, double BuyAndHoldReturn, double MaxDrawdown, int Trades, string ModelStatus);
