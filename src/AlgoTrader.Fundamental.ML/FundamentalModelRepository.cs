using System.Text.Json;
using AlgoTrader.MachineLearning;

namespace AlgoTrader.Fundamental.ML;

public sealed class FundamentalModelRepository(IMlResearchStore store)
{
    public async Task<string> StageAsync(FundamentalModelArtifact model, DateTimeOffset recordedAt,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (model.Id != FundamentalModelArtifact.ComputeId(model) || model.CalibrationKnowledgeThrough >= recordedAt)
        {
            throw new ArgumentException("An intact model must precede its actual staging timestamp.");
        }
        var artifact = MlModelArtifact.Create("fundamental", model.Options.TargetId,
            MlContentIdentity.Compute(new
            {
                model.Profile,
                model.FeatureNames,
                model.KnowledgeMode
            }),
            model.CalibrationKnowledgeThrough, JsonSerializer.SerializeToUtf8Bytes(model));
        await store.StageCandidateAsync(artifact, recordedAt, cancellationToken);
        return artifact.Id;
    }

    public async Task<FundamentalModelArtifact?> ReadAsync(string artifactId, CancellationToken cancellationToken = default)
    {
        var artifact = await store.ReadArtifactAsync(artifactId, cancellationToken);
        if (artifact is null)
        {
            return null;
        }
        artifact.Validate();
        var model = JsonSerializer.Deserialize<FundamentalModelArtifact>(artifact.Payload)
            ?? throw new InvalidDataException("Fundamental artifact payload is missing.");
        if (artifact.EngineId != "fundamental" || artifact.TargetId != model.Options.TargetId
            || artifact.KnowledgeThrough != model.CalibrationKnowledgeThrough
            || artifact.SchemaId != MlContentIdentity.Compute(new
            {
                model.Profile,
                model.FeatureNames,
                model.KnowledgeMode
            })
            || model.Id != FundamentalModelArtifact.ComputeId(model))
        {
            throw new InvalidDataException("Stored fundamental target, schema or model identity does not match.");
        }
        return model;
    }
}
