namespace AlgoTrader.MachineLearning;

public static class MlValidation
{
    public static MlPromotionDecision Compare(MlModelArtifact candidate, MlModelArtifact? current,
        MlValidationPoint[] points, DateTimeOffset asOf, MlPromotionPolicy policy)
    {
        candidate.Validate();
        policy.Validate();
        if (points.Length == 0 || current is not null && (current.TargetId != candidate.TargetId || current.SchemaId != candidate.SchemaId)
            || points.GroupBy(row => (row.Symbol, row.AsOf)).Any(group => group.Count() != 1)
            || points.Any(row => row.AsOf <= candidate.KnowledgeThrough || row.OutcomeKnownAt <= row.AsOf || row.OutcomeKnownAt > asOf
                || string.IsNullOrWhiteSpace(row.Symbol) || current is not null && (row.AsOf <= current.KnowledgeThrough || row.CurrentProbability is null)
                || new[] { row.CandidateProbability, row.BaselineProbability, row.CurrentProbability ?? .5 }.Any(value => !double.IsFinite(value) || value < 0 || value > 1)))
        {
            throw new ArgumentException("Unique paired, target-compatible, mature out-of-sample validation is required.");
        }
        static double Loss(double probability, bool outcome) => Math.Pow(probability - (outcome ? 1 : 0), 2);
        var candidateLoss = points.Select(row => Loss(row.CandidateProbability, row.Outcome)).ToArray();
        var frequencyLoss = points.Select(row => Loss(row.BaselineProbability, row.Outcome)).ToArray();
        var currentLoss = current is null ? null : points.Select(row => Loss(row.CurrentProbability!.Value, row.Outcome)).ToArray();
        var dates = points.Select(row => DateOnly.FromDateTime(row.AsOf.UtcDateTime)).ToArray();
        var lower = LowerBound(dates, frequencyLoss.Zip(candidateLoss, (reference, proposed) => reference - proposed).ToArray(), policy);
        double? currentLower = currentLoss is null ? null : LowerBound(dates, currentLoss.Zip(candidateLoss, (reference, proposed) => reference - proposed).ToArray(), policy);
        var sessions = dates.Distinct().Count();
        var approved = points.Length >= policy.MinimumRows && sessions >= policy.MinimumSessions
            && points.Select(row => row.Symbol).Distinct(StringComparer.Ordinal).Count() >= policy.MinimumAssets
            && lower > 0 && (currentLower is null || currentLower > 0);
        return new(candidate.Id, current?.Id, candidate.TargetId, candidate.SchemaId, points.Min(row => row.AsOf),
            points.Max(row => row.OutcomeKnownAt), points.Length, sessions, candidateLoss.Average(), frequencyLoss.Average(),
            currentLoss?.Average(), lower, currentLower, MlContentIdentity.Compute(policy), MlContentIdentity.Compute(points), approved);
    }

    private static double LowerBound(DateOnly[] dates, double[] differences, MlPromotionPolicy policy)
    {
        var totals = dates.Select((day, index) => (day, value: differences[index])).GroupBy(row => row.day).OrderBy(group => group.Key)
            .Select(group => (Sum: group.Sum(row => row.value), Count: group.Count())).ToArray();
        var random = new Random(policy.Seed);
        var samples = new double[policy.BootstrapReplicates];
        for (var replicate = 0; replicate < samples.Length; replicate++)
        {
            var sum = 0.0;
            var count = 0;
            for (var offset = 0; offset < totals.Length; offset += policy.BlockSessions)
            {
                var start = random.Next(totals.Length);
                for (var step = 0; step < policy.BlockSessions && offset + step < totals.Length; step++)
                {
                    var value = totals[(start + step) % totals.Length];
                    sum += value.Sum;
                    count += value.Count;
                }
            }
            samples[replicate] = sum / count;
        }
        Array.Sort(samples);
        var rank = .025 * (samples.Length - 1);
        var index = (int)rank;
        return samples[index] + (rank - index) * (samples[Math.Min(index + 1, samples.Length - 1)] - samples[index]);
    }
}
