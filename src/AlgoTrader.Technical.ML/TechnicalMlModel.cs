namespace AlgoTrader.Technical.ML;

public sealed record TechnicalMlModel(string Id, TechnicalMlAlgorithm Algorithm, TechnicalMlProtocol Protocol,
    string[] FeatureNames, string DatasetSha256, string PriceConvention, byte[] Pipeline,
    double CalibrationSlope, double CalibrationIntercept, DateTimeOffset TrainingKnowledgeThrough,
    DateTimeOffset CalibrationKnowledgeThrough, double TrainingPrevalence, int TrainingRows, int CalibrationRows,
    TechnicalMlCalibrationDiagnostics CalibrationDiagnostics,
    string PredictiveValidation = "NotEstablished",
    string TemporalMode = "RetrospectiveReconstructionNotProspectivelyRegistered");
