namespace AlgoTrader.Aggregation;

public sealed record AggregationOptions
{
    public ParameterScoringRule[] Parameters
    {
        get; init;
    } =
    [
        new("Macro", "FEDFUNDS.change", "percentage_points", 0, 1),
        new("Macro", "CPIAUCSL.yoy", "percent", 2, 4),
        new("Macro", "UNRATE.change", "percentage_points", 0, 1),
        new("Equity", "net_margin", "percent", 15, 15, PressureDirection: -1),
        new("News", "sentiment", "lexical-or-model-score[-1,1]", 0, 1, PressureDirection: -1),
        new("Risk", "annualized-volatility", "fraction/year^0.5", 0.2, 0.2)
    ];

    public double RiskGuardrailThreshold { get; init; } = 75;

    public void Validate()
    {
        if (Parameters is not { Length: > 0 and <= 64 }
            || Parameters.Any(rule => rule is null)
            || Parameters.Select(rule => (rule.Agent, rule.Metric)).Distinct().Count() != Parameters.Length
            || !double.IsFinite(RiskGuardrailThreshold) || RiskGuardrailThreshold is < 0 or > 100)
        {
            throw new ArgumentException("Invalid aggregation scoring policy.");
        }
        foreach (var rule in Parameters)
        {
            _ = ParameterScorer.Calculate(rule, null);
        }
    }
}
