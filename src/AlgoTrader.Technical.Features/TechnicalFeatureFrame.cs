namespace AlgoTrader.Technical.ML;

public sealed record TechnicalFeatureFrame(string Symbol, DateTimeOffset AsOf, float[] Features, string SourceSha256);
