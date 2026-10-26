using AlgoTrader.MachineLearning;

namespace AlgoTrader.Ensemble.ML;

public sealed record EnsembleWeightSelection(string Id, double TechnicalWeight, string TargetId,
    string[] ClassOrder, DateTimeOffset SelectionKnowledgeThrough, string ValidationHash,
    EnsembleWeightCandidate[] Candidates)
{
    public static EnsembleWeightSelection Select(EnsembleValidationRow[] rows, double[] weights,
        DateTimeOffset testStart, int minimumRows = 60, int minimumDates = 40)
    {
        if (rows is null || weights is null || minimumRows < 2 || minimumDates < 2 || rows.Length < minimumRows
            || rows.Any(row => row is null || row.Technical is null || row.Fundamental is null)
            || rows.Select(row => row.Technical.DecisionAt).Distinct().Count() < minimumDates
            || rows.Select(row => row.Class).Distinct().Count() < 2
            || rows.Any(row => row.Class < 0 || row.Class >= row.Technical.ClassOrder.Length
                || row.LabelAvailableAt <= row.Technical.DecisionAt || row.LabelAvailableAt >= testStart)
            || rows.GroupBy(row => (row.Technical.Symbol, row.Technical.DecisionAt)).Any(group => group.Count() > 1)
            || weights.Length == 0 || weights.Distinct().Count() != weights.Length
            || weights.Any(weight => !double.IsFinite(weight) || weight is < 0 or > 1))
        {
            throw new ArgumentException("Unique mature OOF validation rows, a frozen grid and adequate support are required.");
        }
        var first = rows[0].Technical;
        if (rows.Any(row => row.Technical.TargetId != first.TargetId
            || row.Technical.HorizonSessions != first.HorizonSessions || row.Technical.Currency != first.Currency
            || !row.Technical.ClassOrder.SequenceEqual(first.ClassOrder)))
        {
            throw new ArgumentException("Weight selection cannot mix targets or class schemas.");
        }
        var labels = rows.Select(row => row.Class).ToArray();
        // Average asset losses within dates before selecting weights, preserving equal date weights.
        ProbabilityMetrics Metrics(double weight)
        {
            var groups = rows.GroupBy(row => row.Technical.DecisionAt).Select(group =>
                ProbabilityMetrics.Compute(group.Select(row => ProbabilityEnsemble.Combine(row.Technical, row.Fundamental, weight).Probabilities).ToArray(),
                    group.Select(row => row.Class).ToArray())).ToArray();
            return new(rows.Length, groups.Average(group => group.LogLoss), groups.Average(group => group.Brier), groups.Average(group => group.Accuracy));
        }
        var candidates = weights.OrderBy(weight => weight).Select(weight => new EnsembleWeightCandidate(weight, Metrics(weight))).ToArray();
        var bestLogLoss = candidates.Min(candidate => candidate.Metrics.LogLoss);
        var tiedLogLoss = candidates.Where(candidate => candidate.Metrics.LogLoss <= bestLogLoss + 1e-12).ToArray();
        var bestBrier = tiedLogLoss.Min(candidate => candidate.Metrics.Brier);
        var winner = tiedLogLoss.Where(candidate => candidate.Metrics.Brier <= bestBrier + 1e-12)
            .OrderByDescending(candidate => candidate.TechnicalWeight).First();
        var result = new EnsembleWeightSelection(string.Empty, winner.TechnicalWeight, first.TargetId, first.ClassOrder.ToArray(),
            rows.Max(row => row.LabelAvailableAt), MlContentIdentity.Compute(rows), candidates);
        return result with
        {
            Id = MlContentIdentity.Compute(result)
        };
    }
}
