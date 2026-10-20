namespace AlgoTrader.Prediction;

public sealed record StaticTechnicalFactor(double? Score, double ConfiguredWeight, double EffectiveWeight,
    double Contribution, double Quality, string? Reason);
