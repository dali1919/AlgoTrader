using AlgoTrader.Domain;

namespace AlgoTrader.Aggregation;

public sealed record AggregationResult(string[] ResultIds, string[] Conflicts, string[] MissingAgents, string Summary)
{
    public ParameterScore[] Parameters { get; init; } = [];
    public DomainScore[] Domains { get; init; } = [];
    public double? StressScore
    {
        get; init;
    }
    public double ObservedStressContribution
    {
        get; init;
    }
    public double Coverage
    {
        get; init;
    }
    public double? RiskGuardrail
    {
        get; init;
    }
    public string[] Scenarios { get; init; } = [];
    public string[] Warnings { get; init; } = [];
    public AggregationOptions? ScoringPolicy
    {
        get; init;
    }
    public string ScoringVersion => ParameterScorer.Version;
}
