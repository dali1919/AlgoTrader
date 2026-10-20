namespace AlgoTrader.Prediction;

public sealed record StaticForwardCell(string AssetId, int Bin, string Regime, StaticForwardMoments Moments);
