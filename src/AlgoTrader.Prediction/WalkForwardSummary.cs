using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

public sealed record WalkForwardSummary(int Count, double? Brier, double? BaselineBrier, double? LogLoss, double? ForecastImpactMae, double? BaselineImpactMae, int TrainedModels, string[] Warnings);
