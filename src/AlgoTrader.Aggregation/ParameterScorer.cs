namespace AlgoTrader.Aggregation;

public static class ParameterScorer
{
    public const string Version = "amplitude-change-trend-v1";

    public static ParameterScore Calculate(ParameterScoringRule rule, double? value, double? baseline = null,
        double? previousBaseline = null, double? eventProbability = null)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (rule.Agent is not ("Macro" or "Equity" or "News" or "Risk")
            || string.IsNullOrWhiteSpace(rule.Metric) || string.IsNullOrWhiteSpace(rule.Unit)
            || (rule.ProbabilityMetric is not null && string.IsNullOrWhiteSpace(rule.ProbabilityMetric))
            || !double.IsFinite(rule.Reference) || !double.IsFinite(rule.Scale) || rule.Scale <= 0
            || !double.IsFinite(rule.Weight) || rule.Weight <= 0 || rule.Weight > 100
            || rule.PressureDirection is not (1 or -1)
            || new[] { value, baseline, previousBaseline, eventProbability }.Any(number => number.HasValue && !double.IsFinite(number.Value))
            || eventProbability is < 0 or > 1 || (previousBaseline.HasValue && !baseline.HasValue))
        {
            throw new ArgumentException("Invalid parameter normalization or nonfinite scoring input.");
        }
        var reasons = new List<string>();
        if (value is null)
        {
            reasons.Add("metric-unavailable");
        }
        if (baseline is null)
        {
            reasons.Add("baseline-unavailable");
        }
        if (previousBaseline is null)
        {
            reasons.Add("trend-history-unavailable");
        }
        if (rule.ProbabilityMetric is not null && eventProbability is null)
        {
            reasons.Add("event-probability-unavailable");
        }
        if (rule.ProbabilityMetric is null && eventProbability is not null)
        {
            throw new ArgumentException("Event probability requires an explicit metric binding.");
        }
        double? amplitude = value.HasValue ? Normalize(value.Value - rule.Reference) : null;
        double? change = value.HasValue && baseline.HasValue ? Normalize(value.Value - baseline.Value) : null;
        double? trend = value.HasValue && baseline.HasValue && previousBaseline.HasValue
            ? Normalize((value.Value - baseline.Value) - (baseline.Value - previousBaseline.Value)) : null;
        double? score = amplitude.HasValue && (rule.ProbabilityMetric is null || eventProbability.HasValue)
            ? Math.Max(amplitude.Value, Math.Max(change ?? 0, trend ?? 0)) * (eventProbability ?? 1) : null;
        var direction = value.HasValue ? Math.Sign(value.Value - rule.Reference) * rule.PressureDirection : 0;
        return new(rule.Agent, rule.Metric, rule.Unit, value, amplitude, change, trend, eventProbability,
            score, score * direction, [], reasons.ToArray());

        double Normalize(double difference)
        {
            if (!double.IsFinite(difference))
            {
                throw new ArgumentException("Scoring difference exceeds the finite numerical profile.");
            }
            return Math.Min(100, Math.Abs(difference) / rule.Scale * 100);
        }
    }
}
