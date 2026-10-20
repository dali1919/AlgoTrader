using AlgoTrader.Domain;

namespace AlgoTrader.Prediction;

public sealed record ResearchBaselineReport(string Id, ResearchBaselineProtocol Protocol, string TemporalMode,
    string[] DatasetIds, ResearchBaselineModel[] Models, ResearchBaselinePrediction[] Predictions,
    ResearchBaselineMetrics Metrics, Dictionary<string, ResearchBaselineMetrics> ByInstrument,
    Dictionary<string, ResearchBaselineMetrics> ByYear, string[] SkippedFolds, string Decision)
{
    public ResearchBaselineUncertainty[] UncertaintyAgainstGlobalBaseline { get; init; } = [];
    public string PredictiveValidation { get; init; } = "NotEstablished";
}
