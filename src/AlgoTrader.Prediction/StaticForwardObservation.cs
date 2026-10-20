namespace AlgoTrader.Prediction;

public sealed record StaticForwardObservation(string AssetId, DateTimeOffset AsOf, DateTimeOffset? OutcomeKnownAt,
    double? StateScore, double? MomentumScore, string Regime, double LogHalfWidth, double? ForwardLogReturn,
    int? Outcome, bool CoreFactorsAvailable = true, double? MomentumChangeScore = null);
