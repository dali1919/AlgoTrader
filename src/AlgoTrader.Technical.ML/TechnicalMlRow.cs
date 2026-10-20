namespace AlgoTrader.Technical.ML;

public sealed record TechnicalMlRow(string Symbol, DateTimeOffset AsOf, float[] Features,
    DateTimeOffset? LabelEndAt, double? ForwardReturn, bool? Label);
