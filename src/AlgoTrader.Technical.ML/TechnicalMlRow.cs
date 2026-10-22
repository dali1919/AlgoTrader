namespace AlgoTrader.Technical.ML;

public sealed record TechnicalMlRow(string Symbol, DateTimeOffset AsOf, float[] Features,
    DateTimeOffset? LabelEndAt, double? ForwardReturn, bool? Label, double? AssetNetReturn = null,
    double? BenchmarkReturn = null, string? SourceSha256 = null);
