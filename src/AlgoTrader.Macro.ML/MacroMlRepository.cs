using System.Text.Json;
using AlgoTrader.MachineLearning;

namespace AlgoTrader.Macro.ML;

public sealed class MacroMlRepository(IMlResearchStore store)
{
    public async Task<string> StageAsync(MacroMlModel model, DateTimeOffset recordedAt, CancellationToken cancellationToken = default)
    {
        _ = new MacroMlPredictor(model);
        if (model.KnowledgeThrough >= recordedAt)
        {
            throw new ArgumentException("Macro staging must follow training knowledge.");
        }
        var artifact = MlModelArtifact.Create(MacroMlModel.Engine, model.Options.TargetId, model.Options.SchemaId,
            model.KnowledgeThrough, JsonSerializer.SerializeToUtf8Bytes(model));
        await store.StageCandidateAsync(artifact, recordedAt, cancellationToken);
        return artifact.Id;
    }

    public async Task<MacroMlModel?> ReadAsync(string id, CancellationToken cancellationToken = default)
    {
        var artifact = await store.ReadArtifactAsync(id, cancellationToken);
        if (artifact is null)
        {
            return null;
        }
        artifact.Validate();
        var model = JsonSerializer.Deserialize<MacroMlModel>(artifact.Payload) ?? throw new InvalidDataException("Missing macro artifact payload.");
        if (artifact.EngineId != MacroMlModel.Engine || artifact.TargetId != model.Options.TargetId || artifact.SchemaId != model.Options.SchemaId
            || artifact.KnowledgeThrough != model.KnowledgeThrough || model.Id != MacroMlModel.ComputeId(model))
        {
            throw new InvalidDataException("Stored macro artifact provenance is incompatible.");
        }
        return model;
    }
}
