using AlgoTrader.MachineLearning;

namespace ScopeStudy;

public sealed record PointReturnModel(string Id, byte[] Pipeline, CompleteCorporateTransform Transform,
    string TargetId, DateTimeOffset TrainingKnowledgeThrough, string TrainingSha256)
{
    public static string ComputeId(PointReturnModel model) => MlContentIdentity.Compute(model with { Id = string.Empty });
}
