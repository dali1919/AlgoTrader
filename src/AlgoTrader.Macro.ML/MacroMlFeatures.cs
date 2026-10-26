using AlgoTrader.MachineLearning;

namespace AlgoTrader.Macro.ML;

public sealed record MacroMlFeatures(string Id, string Symbol, DateTimeOffset DecisionAt, string SchemaId, float[] Values, string[] SourceVersions)
{
    public static string ComputeId(MacroMlFeatures value) => MlContentIdentity.Compute(value with { Id = string.Empty });

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Symbol) || string.IsNullOrWhiteSpace(SchemaId) || Values is null || Values.Length != 12
            || Values.Any(value => !float.IsFinite(value)) || SourceVersions is null
            || Enumerable.Range(0, 6).Any(i => Values[2 * i + 1] is not (0 or 1) || Values[2 * i + 1] == 0 && Values[2 * i] != 0)
            || Id != ComputeId(this))
        {
            throw new ArgumentException("An intact dated macro feature snapshot with explicit missingness is required.");
        }
    }
}
