using AlgoTrader.Technical.ML;

namespace AlgoTrader.HostV6;

public sealed record NativeTechnicalTrainingRequest(string[] Symbols, DateTimeOffset From, DateTimeOffset DataThrough,
    DateTimeOffset CalibrationStart, DateTimeOffset ValidationStart, TechnicalTrendProtocol[] Horizons,
    TechnicalMlAlgorithm Algorithm = TechnicalMlAlgorithm.LogisticRegression,
    string TemporalMode = "HistoricalReconstruction");
