using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

public sealed record DiscoveryLearningReport(RetrospectiveStudy PhaseA, WalkForwardPoint[] PhaseB, WalkForwardSummary Validation, ModelComparison[]? Comparisons = null);
