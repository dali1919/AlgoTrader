using AlgoTrader.MachineLearning;

namespace NativeFundamental;

public sealed record AugmentedModel(string Id, string Variant, string[] FeatureNames, byte[] Pipeline, double InverseTemperature,
    DateTimeOffset TrainingKnowledgeThrough, DateTimeOffset CalibrationKnowledgeThrough,
    string TrainingSha256, string CalibrationSha256)
{
    public static string ComputeId(AugmentedModel model) => MlContentIdentity.Compute(model with { Id = string.Empty });
}
