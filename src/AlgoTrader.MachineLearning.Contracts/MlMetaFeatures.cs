namespace AlgoTrader.MachineLearning;

public static class MlMetaFeatures
{
    public static float[] Assemble(IEnumerable<MlEngineSignal> signals, string[] requiredEngines,
        string targetId, int horizonSessions, string currency, DateTimeOffset asOf)
    {
        ArgumentNullException.ThrowIfNull(signals);
        ArgumentNullException.ThrowIfNull(requiredEngines);
        var rows = signals.ToArray();
        if (requiredEngines.Length == 0 || requiredEngines.Distinct(StringComparer.Ordinal).Count() != requiredEngines.Length
            || rows.Length != requiredEngines.Length || rows.Select(row => row.EngineId).Distinct(StringComparer.Ordinal).Count() != rows.Length
            || rows.Any(row => string.IsNullOrWhiteSpace(row.ModelId) || row.AsOf != asOf || row.ModelKnowledgeThrough >= asOf || row.TargetId != targetId
                || row.HorizonSessions != horizonSessions || row.Currency != currency || row.Origin is not ("OutOfSample" or "Prospective")
                || !double.IsFinite(row.Probability) || row.Probability < 0 || row.Probability > 1)
            || requiredEngines.Any(engine => rows.All(row => row.EngineId != engine)))
        {
            throw new ArgumentException("Every declared engine must supply a compatible genuinely out-of-sample signal; missing engines are not zero-filled.");
        }
        return requiredEngines.Select(engine => (float)rows.Single(row => row.EngineId == engine).Probability).ToArray();
    }
}
