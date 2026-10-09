using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

public sealed record ModelComparison(FeatureSet Features, WalkForwardSummary Validation);
