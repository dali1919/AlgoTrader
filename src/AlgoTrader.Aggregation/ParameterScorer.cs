namespace AlgoTrader.Aggregation;

public static class ParameterScorer
{
    public const string Version = "amplitude-change-trend-v1";

    public static ParameterScore Calculate(ParameterScoringRule rule, double? value, double? baseline = null,
        double? previousBaseline = null, double? eventProbability = null)
    {
        throw new NotImplementedException("PR E scoring implementation follows verified red tests.");
    }
}
