namespace AlgoTrader.Prediction;

public sealed record StaticTechnicalResult(string AssetId, DateTimeOffset AsOf, DateTimeOffset? DataAsOf,
    StaticTechnicalWeightSnapshot WeightSnapshot, string SnapshotId, string SourceVersion, DateTimeOffset SnapshotAvailableAt, string Regime, string RiskRegime,
    double? Score, double Confidence, double Coverage, double Strength, double Agreement, double Contradiction,
    double DataQuality, double? RiskLevel, string Status, IReadOnlyList<string> Reasons,
    IReadOnlyDictionary<string, StaticTechnicalVariable> Variables,
    IReadOnlyDictionary<string, StaticTechnicalFactor> Factors, IReadOnlyList<StaticTechnicalPivot> Pivots);
