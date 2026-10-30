using System.Text.Json.Serialization;
using AlgoTrader.MachineLearning;

namespace NativeFundamental;

public sealed record AugmentedModel(string Id, string Variant, string[] FeatureNames, byte[] Pipeline, double InverseTemperature,
    DateTimeOffset TrainingKnowledgeThrough, DateTimeOffset CalibrationKnowledgeThrough,
    string TrainingSha256, string CalibrationSha256,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TargetId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int HorizonSessions = 0)
{
    public static string ComputeId(AugmentedModel model) => MlContentIdentity.Compute(model with { Id = string.Empty });
}
