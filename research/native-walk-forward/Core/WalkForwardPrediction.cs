namespace NativeWalkForward;

public sealed record WalkForwardPrediction(string Symbol, DateTimeOffset AsOf, DateTimeOffset LabelEndAt,
    int Class, double ForwardReturn, float Return60, string Horizon, int HorizonSessions, string Fold, string Algorithm,
    string ModelId, DateTimeOffset TrainingKnowledgeThrough, DateTimeOffset CalibrationKnowledgeThrough,
    string? FeatureSourceSha256, double[] Probabilities, double[] FrequencyProbabilities, double[] MomentumProbabilities,
    double[] RawProbabilities, double[] CalibratedProbabilities);
