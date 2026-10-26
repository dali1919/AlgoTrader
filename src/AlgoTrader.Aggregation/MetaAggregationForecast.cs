using AlgoTrader.Ensemble.ML;

namespace AlgoTrader.Aggregation;

public sealed record MetaAggregationForecast(string Symbol, string TargetId, int HorizonSessions, string Currency,
    string[] ClassOrder, double[] Probabilities, string Mode, string ModelId, string ArtifactId,
    string SnapshotId, string SourceSha256, DateTimeOffset FeatureAsOf, DateTimeOffset IssuedAt)
{
    public MetaTargetDefinition? TechnicalTarget
    {
        get; init;
    }
    public MetaTargetDefinition? FundamentalTarget
    {
        get; init;
    }
    public string[] ContextFeatures { get; init; } = [];
    public string[] MissingContext { get; init; } = [];
    public string ContextKnowledgeMode { get; init; } = "StrictObservedAsOf";
    public double Confidence => Probabilities.Max();
    public string FutureTrend => ClassOrder[Array.IndexOf(Probabilities, Probabilities.Max())];
}
