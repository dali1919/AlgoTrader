namespace AlgoTrader.Ensemble.ML;

public static class LearnedOofHistory
{
    public static EnsembleValidationRow[] Merge(EnsembleValidationRow[] previous, EnsembleValidationRow[] current,
        DateTimeOffset cutoff, string[] developmentSymbols)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(developmentSymbols);
        var rows = previous.Concat(current).ToArray();
        foreach (var row in rows)
        {
            if (row is null || row.Technical is null || row.Fundamental is null
                || !developmentSymbols.Contains(row.Technical.Symbol, StringComparer.Ordinal)
                || row.LabelAvailableAt >= cutoff || row.LabelAvailableAt <= row.Technical.DecisionAt
                || row.Class < 0 || row.Class >= row.Technical.ClassOrder.Length)
            {
                throw new ArgumentException("OOF history must contain only mature development evidence.");
            }
            LearnedEnsembleFeatures.Build(row.Technical, row.Fundamental, 1e-12);
        }
        if (rows.Select(row => row.Technical.TargetId).Distinct(StringComparer.Ordinal).Count() > 1)
        {
            throw new ArgumentException("Independent target histories must not be pooled.");
        }
        var groups = rows.GroupBy(row => (row.Technical.Symbol, row.Technical.DecisionAt)).ToArray();
        if (groups.Any(group => group.Select(row => (row.Class, row.LabelAvailableAt)).Distinct().Count() > 1))
        {
            throw new ArgumentException("Overlapping folds cannot disagree about the same target outcome.");
        }
        // Producer recency, never realized accuracy, resolves overlap between eligible OOF folds.
        return groups.Select(group => group.OrderByDescending(row => row.Technical.KnowledgeThrough > row.Fundamental.KnowledgeThrough
                ? row.Technical.KnowledgeThrough : row.Fundamental.KnowledgeThrough)
            .ThenBy(row => row.Technical.ModelId, StringComparer.Ordinal).ThenBy(row => row.Fundamental.ModelId, StringComparer.Ordinal).First())
            .OrderBy(row => row.Technical.DecisionAt).ThenBy(row => row.Technical.Symbol, StringComparer.Ordinal).ToArray();
    }
}
