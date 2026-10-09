using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

public sealed record WalkForwardPoint(string Id, string Symbol, DateTimeOffset AsOf, DateTimeOffset ModelCutoff, double Probability, double Baseline, bool Outcome, double? ActualForwardReturn, double? ConditionalImpact, string[] EvidenceIds, double? ExpectedReturn = null);
