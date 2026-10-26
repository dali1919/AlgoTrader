using AlgoTrader.MachineLearning;

namespace AlgoTrader.Macro.ML;

public sealed record MacroMlModel(string Id, MacroMlOptions Options, byte[] Pipeline, double InverseTemperature,
    DateTimeOffset TrainingKnowledgeThrough, DateTimeOffset CalibrationStart, DateTimeOffset KnowledgeThrough,
    int[] TrainingClassCounts, int[] CalibrationClassCounts, string[] DevelopmentSymbols, string DatasetHash)
{
    public const string Engine = "macro-lightgbm";
    public static string ComputeId(MacroMlModel value) => MlContentIdentity.Compute(value with { Id = string.Empty });
}
