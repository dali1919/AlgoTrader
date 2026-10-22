namespace AlgoTrader.MachineLearning;

public sealed record MlModelArtifact(string Id, string EngineId, string TargetId, string SchemaId,
    DateTimeOffset KnowledgeThrough, byte[] Payload)
{
    public static MlModelArtifact Create(string engineId, string targetId, string schemaId,
        DateTimeOffset knowledgeThrough, byte[] payload)
    {
        var artifact = new MlModelArtifact(string.Empty, engineId, targetId, schemaId, knowledgeThrough, payload.ToArray());
        return artifact with
        {
            Id = artifact.ContentId()
        };
    }

    public string ContentId() => MlContentIdentity.Compute(this with { Id = string.Empty });

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(EngineId) || string.IsNullOrWhiteSpace(TargetId) || string.IsNullOrWhiteSpace(SchemaId)
            || Payload.Length == 0 || Id != ContentId())
        {
            throw new ArgumentException("A content-bound model artifact and explicit target/schema are required.");
        }
    }
}
