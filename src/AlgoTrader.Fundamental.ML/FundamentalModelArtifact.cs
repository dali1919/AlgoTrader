using AlgoTrader.MachineLearning;
using AlgoTrader.Fundamental.Features;

namespace AlgoTrader.Fundamental.ML;

public sealed record FundamentalModelArtifact(string Id, FundamentalTrainingOptions Options,
    string Profile, string[] FeatureNames, FundamentalKnowledgeMode KnowledgeMode,
    FundamentalPreprocessor Preprocessor, byte[] Pipeline, double InverseTemperature,
    DateTimeOffset TrainingKnowledgeThrough, DateTimeOffset CalibrationKnowledgeThrough,
    string DatasetHash, double[] ReferenceProbabilities, int TrainingRows, int CalibrationRows)
{
    public static string ComputeId(FundamentalModelArtifact model)
        => MlContentIdentity.Compute(model with
        {
            Id = string.Empty
        });
}
