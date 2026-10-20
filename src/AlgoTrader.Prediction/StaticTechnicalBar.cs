namespace AlgoTrader.Prediction;

public sealed record StaticTechnicalBar(DateTimeOffset Session, DateTimeOffset AvailableAt,
    double Close, double? High, double? Low, double? Volume, bool VolumeQualified,
    string PriceConvention, string Feed, string SourceSha256, bool OhlcQualified = false);
