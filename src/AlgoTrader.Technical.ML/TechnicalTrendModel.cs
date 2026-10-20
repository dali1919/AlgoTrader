using AlgoTrader.MachineLearning;

namespace AlgoTrader.Technical.ML;

public sealed record TechnicalTrendModel(string Id, TechnicalTrendProtocol Protocol, TechnicalMlAlgorithm Algorithm,
    string DatasetSha256, string[] FeatureNames, byte[] Pipeline, double CalibrationInverseTemperature,
    DateTimeOffset TrainingKnowledgeThrough, DateTimeOffset CalibrationKnowledgeThrough,
    double[] TrainingFrequencies, Dictionary<string, double[]> AssetTrainingFrequencies, int TrainingRows, int CalibrationRows)
{
    public static string ComputeId(TechnicalTrendModel model) => MlContentIdentity.Compute(model with { Id = string.Empty });
}
