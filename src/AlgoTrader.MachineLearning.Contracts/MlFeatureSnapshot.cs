namespace AlgoTrader.MachineLearning;

public sealed record MlFeatureSnapshot(string Id, string EngineId, string Symbol, DateTimeOffset AsOf,
    DateTimeOffset RecordedAt, string SchemaId, string SourceSha256, float[] Values)
{
    public static MlFeatureSnapshot Create(string engineId, string symbol, DateTimeOffset asOf,
        DateTimeOffset recordedAt, string schemaId, string sourceSha256, float[] values)
    {
        var row = new MlFeatureSnapshot(string.Empty, engineId, symbol, asOf, recordedAt, schemaId, sourceSha256, values.ToArray());
        row = row with
        {
            Id = row.ContentId()
        };
        row.Validate();
        return row;
    }

    public string ContentId() => MlContentIdentity.Compute(new { EngineId, Symbol, AsOf, SchemaId, SourceSha256, Values });

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(EngineId) || string.IsNullOrWhiteSpace(Symbol) || string.IsNullOrWhiteSpace(SchemaId)
            || SourceSha256.Length != 64 || !SourceSha256.All(Uri.IsHexDigit) || RecordedAt < AsOf
            || Values.Length == 0 || Values.Any(value => !float.IsFinite(value)) || Id != ContentId())
        {
            throw new ArgumentException("Immutable finite feature content, source identity and explicit recording time are required.");
        }
    }
}
