namespace AlgoTrader.Prediction;

public static class ResearchBaselineEvaluation
{
    public static ResearchBaselineMetrics Evaluate(ResearchBaselinePrediction[] rows)
    {
        if (rows.Length == 0 || rows.Any(row => new[] { row.Probability, row.GlobalBaseline, row.AssetBaseline }
            .Any(value => !double.IsFinite(value) || value is < 0 or > 1)))
        {
            throw new ArgumentException("Nonempty finite probability predictions are required.");
        }
        var outcomes = rows.Select(row => row.Outcome).ToArray();
        var probabilities = rows.Select(row => row.Probability).ToArray();
        var metrics = EventProbabilityTrainer.Evaluate(outcomes, probabilities, 0);
        var global = rows.Average(row => Math.Pow(row.GlobalBaseline - (row.Outcome ? 1 : 0), 2));
        var asset = rows.Average(row => Math.Pow(row.AssetBaseline - (row.Outcome ? 1 : 0), 2));
        var positives = outcomes.Count(value => value);
        var seen = 0;
        var truePositives = 0;
        var precision = 0.0;
        // Evaluate ties as one threshold; row order must not improve average precision.
        foreach (var group in rows.GroupBy(row => row.Probability).OrderByDescending(group => group.Key))
        {
            var groupPositives = group.Count(row => row.Outcome);
            seen += group.Count();
            truePositives += groupPositives;
            precision += (double)groupPositives * truePositives / seen;
        }
        return new(rows.Length, positives, (double)positives / rows.Length, metrics.Brier, global, asset,
            global > 0 ? 1 - metrics.Brier / global : null, asset > 0 ? 1 - metrics.Brier / asset : null,
            metrics.LogLoss, positives > 0 ? precision / positives : null, metrics.Bins);
    }
}
