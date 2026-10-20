namespace AlgoTrader.Prediction;

public static class ResearchBaselineBootstrap
{
    public static ResearchBaselineUncertainty Estimate(ResearchBaselinePrediction[] rows, int blockSessions = 20,
        int replicates = 200, int seed = 1731)
    {
        if (blockSessions is < 1 or > 252 || replicates is < 100 or > 10000)
        {
            throw new ArgumentException("Bounded blocks and at least 100 replicates are required.");
        }
        _ = ResearchBaselineEvaluation.Evaluate(rows);
        var sessions = rows.GroupBy(row => DateOnly.FromDateTime(row.AsOf.UtcDateTime)).OrderBy(group => group.Key)
            .Select(group => new
            {
                Difference = group.OrderBy(row => row.Symbol, StringComparer.Ordinal).Sum(row =>
                    Math.Pow(row.Probability - (row.Outcome ? 1 : 0), 2)
                    - Math.Pow(row.GlobalBaseline - (row.Outcome ? 1 : 0), 2)),
                Count = group.Count()
            }).ToArray();
        if (sessions.Length < blockSessions)
        {
            throw new ArgumentException("Too few sessions for the declared dependence block.");
        }
        var random = new Random(seed);
        var differences = new double[replicates];
        for (var replicate = 0; replicate < replicates; replicate++)
        {
            var sum = 0.0;
            var count = 0;
            for (var drawn = 0; drawn < sessions.Length;)
            {
                var start = random.Next(sessions.Length);
                for (var offset = 0; offset < blockSessions && drawn < sessions.Length; offset++, drawn++)
                {
                    // Draw all assets of a session together; circular blocks preserve local time dependence.
                    var session = sessions[(start + offset) % sessions.Length];
                    sum += session.Difference;
                    count += session.Count;
                }
            }
            differences[replicate] = sum / count;
        }
        Array.Sort(differences);
        return new(blockSessions, replicates, seed, differences[(int)(0.025 * (replicates - 1))],
            differences[(int)(0.975 * (replicates - 1))]);
    }
}
