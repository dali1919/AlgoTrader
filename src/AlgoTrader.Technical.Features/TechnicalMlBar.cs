namespace AlgoTrader.Technical.ML;

public sealed record TechnicalMlBar(DateOnly Session, DateTimeOffset AvailableAt, double Open, double High, double Low, double Close,
    double? Volume = null, bool VolumeQualified = false);
