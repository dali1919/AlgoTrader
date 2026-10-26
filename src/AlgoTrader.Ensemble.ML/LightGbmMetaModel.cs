using AlgoTrader.MachineLearning;

namespace AlgoTrader.Ensemble.ML;

public sealed record LightGbmMetaModel(string Id, LightGbmMetaOptions Options, string TargetId, int HorizonSessions,
    string Currency, string[] ClassOrder, string[] FeatureNames, byte[] Pipeline, double InverseTemperature,
    DateTimeOffset TrainingKnowledgeThrough, DateTimeOffset CalibrationStart, DateTimeOffset CalibrationKnowledgeThrough,
    int[] TrainingClassCounts, int[] CalibrationClassCounts, string[] DevelopmentSymbols, string[] TrainedAssetClasses,
    Dictionary<string, int> ObservedContextCounts, string OofDatasetHash)
{
    public const string Engine = "aggregation-meta";
    public static string ComputeId(LightGbmMetaModel model) => MlContentIdentity.Compute(model with { Id = string.Empty });
    public string SchemaId => LightGbmMetaFeatures.SchemaId(ClassOrder, Options, TargetId, HorizonSessions, Currency);
}
