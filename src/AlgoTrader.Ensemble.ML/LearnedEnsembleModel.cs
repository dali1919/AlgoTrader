using AlgoTrader.MachineLearning;

namespace AlgoTrader.Ensemble.ML;

public sealed record LearnedEnsembleModel(string Id, LearnedEnsembleOptions Options, string TargetId,
    int HorizonSessions, string Currency, string[] ClassOrder, string[] FeatureNames, byte[] Pipeline,
    float[][] Coefficients, float[] Biases, double InverseTemperature,
    DateTimeOffset TrainingKnowledgeThrough, DateTimeOffset CalibrationStart, DateTimeOffset CalibrationKnowledgeThrough,
    int TrainingRows, int CalibrationRows, int PurgedRows, int[] TrainingClassCounts, int[] CalibrationClassCounts,
    string[] DevelopmentSymbols, string OofDatasetHash)
{
    public static string ComputeId(LearnedEnsembleModel model)
        => MlContentIdentity.Compute(model with
        {
            Id = string.Empty
        });
}
