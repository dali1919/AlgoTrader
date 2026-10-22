namespace AlgoTrader.Technical.ML;

public sealed record TechnicalMlFold(string Id, DateTimeOffset CalibrationStart,
    DateTimeOffset TestStart, DateTimeOffset TestEnd);
