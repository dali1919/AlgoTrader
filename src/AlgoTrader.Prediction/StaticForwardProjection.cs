namespace AlgoTrader.Prediction;

public sealed record StaticForwardProjection(string AssetId, DateTimeOffset AsOf, string ModelId,
    string TargetId, int HorizonSessions, string ProtocolFingerprint, double? TechnicalStateScore,
    double ExpectedNormalizedReturn, double ExpectedLogReturn, double NeutralLowerLogReturn,
    double NeutralUpperLogReturn, double DispersionNormalizedReturn, double DispersionLowerLogReturn,
    double DispersionUpperLogReturn, IReadOnlyList<double> Probabilities, IReadOnlyList<double> PriorProbabilities,
    double ForwardBias, int ExpectedClass, int MostLikelyClass, int? ProjectedClass, string DecisionStatus,
    string UsedFeature, int CellSupport, int AssetSupport, int GlobalSupport, double LowSupportRisk,
    string ReliabilityStatus, StaticForwardValidationEvidence? HistoricalReliability, IReadOnlyList<string> Reasons);
