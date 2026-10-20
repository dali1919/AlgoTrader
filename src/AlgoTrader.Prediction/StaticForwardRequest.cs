namespace AlgoTrader.Prediction;

public sealed record StaticForwardRequest(string AssetId, DateTimeOffset AsOf, double? StateScore,
    double? MomentumScore, string Regime, double LogHalfWidth, bool CoreFactorsAvailable = true,
    double? MomentumChangeScore = null, string? ProtocolFingerprint = null);
