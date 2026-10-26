using System.Text.Json;
using AlgoTrader.MachineLearning;

namespace AlgoTrader.Ensemble.ML;

public sealed class LightGbmMetaRepository(IMlResearchStore store)
{
    public async Task<string> StageAsync(LightGbmMetaModel model, DateTimeOffset recordedAt, CancellationToken cancellationToken = default)
    {
        _ = new LightGbmMetaPredictor(model);
        if (model.CalibrationKnowledgeThrough >= recordedAt)
        {
            throw new ArgumentException("A trained model must precede its actual staging timestamp.");
        }
        var artifact = MlModelArtifact.Create(LightGbmMetaModel.Engine, model.TargetId, model.SchemaId,
            model.CalibrationKnowledgeThrough, JsonSerializer.SerializeToUtf8Bytes(model));
        await store.StageCandidateAsync(artifact, recordedAt, cancellationToken);
        return artifact.Id;
    }

    public async Task<LightGbmMetaModel?> ReadAsync(string id, CancellationToken cancellationToken = default)
    {
        var artifact = await store.ReadArtifactAsync(id, cancellationToken);
        if (artifact is null)
        {
            return null;
        }
        artifact.Validate();
        var model = JsonSerializer.Deserialize<LightGbmMetaModel>(artifact.Payload)
            ?? throw new InvalidDataException("Missing LightGBM model payload.");
        if (artifact.EngineId != LightGbmMetaModel.Engine || artifact.TargetId != model.TargetId
            || artifact.SchemaId != model.SchemaId || artifact.KnowledgeThrough != model.CalibrationKnowledgeThrough
            || model.Id != LightGbmMetaModel.ComputeId(model))
        {
            throw new InvalidDataException("Stored LightGBM model identity, target or schema mismatch.");
        }
        return model;
    }
}
