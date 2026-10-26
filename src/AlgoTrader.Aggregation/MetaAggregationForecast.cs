namespace AlgoTrader.Aggregation;

public sealed record MetaAggregationForecast(string Symbol, string TargetId, int HorizonSessions, string Currency,
    string[] ClassOrder, double[] Probabilities, string Mode, string ModelId, string ArtifactId,
    string SnapshotId, string SourceSha256, DateTimeOffset FeatureAsOf, DateTimeOffset IssuedAt)
{
    public MetaAggregationTarget? TechnicalTarget
    {
        get; init;
    }
    public MetaAggregationTarget? FundamentalTarget
    {
        get; init;
    }
    public MetaAggregationTarget? MacroTarget
    {
        get; init;
    }
    public string? MacroKnowledgeMode
    {
        get; init;
    }
    public string[] ContextFeatures { get; init; } = [];
    public string[] MissingContext { get; init; } = [];
    public string ContextKnowledgeMode { get; init; } = "StrictObservedAsOf";
    public double Confidence => Probabilities.Max();
    public string FutureTrend => ClassOrder[Array.IndexOf(Probabilities, Probabilities.Max())];
}
