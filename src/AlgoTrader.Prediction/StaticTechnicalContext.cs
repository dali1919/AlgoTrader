namespace AlgoTrader.Prediction;

public sealed record StaticTechnicalContext(string AssetId, DateTimeOffset AsOf, string Regime);
