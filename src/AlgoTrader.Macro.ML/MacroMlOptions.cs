using System.Text.Json.Serialization;
using AlgoTrader.MachineLearning;

namespace AlgoTrader.Macro.ML;

public sealed record MacroMlOptions(string TargetId, int HorizonSessions, string Currency, string[] ClassOrder,
    string KnowledgeMode = "StrictObservedAsOf", int MaximumAgeDays = 100, int NumberOfIterations = 80,
    int NumberOfLeaves = 7, int MinimumExampleCountPerLeaf = 10, double LearningRate = .03, int Seed = 1919,
    double CalibrationFraction = .25, int MinimumTrainingDates = 120, int MinimumCalibrationDates = 40,
    int MinimumClassSupport = 10,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? CalibrationMonths = null)
{
    public string SchemaId => MlContentIdentity.Compute(new { Version = "Macro-US-3Series-v1", KnowledgeMode, MaximumAgeDays, Features = MacroMlFeatureBuilder.FeatureNames });

    public void Validate()
    {
        if (CalibrationMonths is < 1 or > 36 || string.IsNullOrWhiteSpace(TargetId) || HorizonSessions < 1 || Currency != "USD" || ClassOrder is null
            || ClassOrder.Length is < 2 or > 10 || ClassOrder.Any(string.IsNullOrWhiteSpace) || ClassOrder.Distinct().Count() != ClassOrder.Length
            || KnowledgeMode is not ("StrictObservedAsOf" or "HistoricalReconstruction") || MaximumAgeDays is < 1 or > 365
            || NumberOfIterations is < 1 or > 10000 || NumberOfLeaves is < 2 or > 1024 || MinimumExampleCountPerLeaf < 1
            || !double.IsFinite(LearningRate) || LearningRate is <= 0 or > 1 || !double.IsFinite(CalibrationFraction)
            || CalibrationFraction is <= 0 or >= .5 || MinimumTrainingDates < 2 || MinimumCalibrationDates < 2 || MinimumClassSupport < 1)
        {
            throw new ArgumentException("A bounded US macro classifier with explicit target, ordered classes and knowledge policy is required.");
        }
    }
}
