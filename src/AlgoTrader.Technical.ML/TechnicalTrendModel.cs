using System.Text.Json.Serialization;
using AlgoTrader.MachineLearning;

namespace AlgoTrader.Technical.ML;

public sealed record TechnicalTrendModel(string Id, TechnicalTrendProtocol Protocol, TechnicalMlAlgorithm Algorithm,
    string DatasetSha256, string[] FeatureNames, byte[] Pipeline, double CalibrationInverseTemperature,
    DateTimeOffset TrainingKnowledgeThrough, DateTimeOffset CalibrationKnowledgeThrough,
    double[] TrainingFrequencies, Dictionary<string, double[]> AssetTrainingFrequencies, int TrainingRows, int CalibrationRows,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TechnicalTrendSelectionDecision? Selection = null)
{
    public static string ComputeId(TechnicalTrendModel model) => MlContentIdentity.Compute(model with { Id = string.Empty });

    internal string DescribeCalibration()
    {
        if (!Protocol.CalibrationOptions.Enabled)
        {
            return "DisabledIdentity";
        }
        if (Selection is null)
        {
            return "LegacyFittedOnFullCalibration";
        }
        if (Selection.Candidates.Any(candidate => candidate.Mode == "Calibrated"))
        {
            return "FittedOnPurgedInnerPartition";
        }
        return "InsufficientSupportIdentityOnly";
    }
}

