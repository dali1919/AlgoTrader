using System.Security.Cryptography;
using System.Text.Json;
using AlgoTrader.HostV6;
using AlgoTrader.MachineLearning;
using AlgoTrader.Persistence.MachineLearning.Sqlite;
using AlgoTrader.Technical.ML;
using NativeWalkForward;

if (args.Length == 2 && args[0] == "--verify")
{
    var root = args[1];
    var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
    var specification = JsonSerializer.Deserialize<WalkForwardSettings>(await File.ReadAllTextAsync(Path.Combine(root, "settings.json")), json)
        ?? throw new InvalidDataException("Missing registered settings.");
    var sources = JsonSerializer.Deserialize<TechnicalMlSeries[]>(await File.ReadAllTextAsync(Path.Combine(root, "source-series.json")), json)
        ?? throw new InvalidDataException("Missing frozen native series.");
    var cells = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(root, "cells.json"))).RootElement;
    var result = new List<TechnicalTrendEvaluation>();
    foreach (var horizon in specification.Horizons)
    {
        var protocol = new TechnicalTrendProtocol(horizon.Name, horizon.HorizonSessions, horizon.Boundaries);
        var rows = sources.SelectMany(series => TechnicalMlDataset.Build(series, protocol.ReturnProtocol)).ToArray();
        foreach (var cell in cells.EnumerateArray().Where(cell => cell.GetProperty("status").GetString() == "Evaluated"
            && cell.GetProperty("id").GetString()!.StartsWith(horizon.Name + "-", StringComparison.Ordinal)))
        {
            var id = cell.GetProperty("id").GetString()!;
            var support = cell.GetProperty("support");
            var split = TechnicalMlSplit.Create(rows, support.GetProperty("calibrationStart").GetDateTimeOffset(),
                support.GetProperty("testStart").GetDateTimeOffset(), support.GetProperty("testEnd").GetDateTimeOffset(), specification.EvaluationCutoff);
            var mature = split.Test.Where(row => row.ForwardReturn.HasValue && row.LabelEndAt <= specification.EvaluationCutoff).ToArray();
            var issuedModel = JsonSerializer.Deserialize<TechnicalTrendModel>(await File.ReadAllTextAsync(Path.Combine(root, id + ".model.json")), json)
                ?? throw new InvalidDataException("Missing issued native model.");
            result.Add(TechnicalTrendEvaluation.Evaluate(issuedModel, mature, new TechnicalTrendPredictor(), id.Split('-')[1], specification.EvaluationCutoff));
        }
    }
    if (result.Count == 0)
    {
        throw new InvalidDataException("Native verification requires issued evaluated models.");
    }
    await using var destination = new FileStream(Path.Combine(root, "native-evaluation.json"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
    await JsonSerializer.SerializeAsync(destination, result, json);
    return;
}
if (args.Length != 5)
{
    throw new ArgumentException("Expected: protocol.json readonly-risk.db artifact-id new-output-directory registered-protocol-commit");
}
var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
var rawProtocol = await File.ReadAllBytesAsync(args[0]);
var settings = JsonSerializer.Deserialize<WalkForwardSettings>(rawProtocol, options) ?? throw new InvalidDataException("Missing protocol.");
var store = new SqliteMlResearchStore($"Data Source={Path.GetFullPath(args[1])};Mode=ReadOnly;Pooling=False", NativeTechnicalPipeline.EngineId);
var artifact = await store.ReadArtifactAsync(args[2]) ?? throw new InvalidDataException("Frozen native artifact is absent.");
artifact.Validate();
var model = JsonSerializer.Deserialize<NativeTechnicalModel>(artifact.Payload) ?? throw new InvalidDataException("Missing native bundle.");
if (artifact.SchemaId != TechnicalFeatureBuilder.SchemaId || model.TrainingInputs.Length != settings.Symbols.Length
    || model.TrainingInputs.Any(input => input.CloseConvention != "ConsolidatedDaily"
        || input.Series.PriceConvention != "SplitAdjustedOHLCNoDividends"
        || input.Sha256 != MlContentIdentity.Compute(input with { Sha256 = string.Empty })
        || input.Sources.Any(source => source.Provider != "Alpaca" || source.Adjustment != "SplitAdjusted" || source.RecordedAtUtc > input.KnownThrough))
    || args[4].Length != 40 || !args[4].All(Uri.IsHexDigit))
{
    throw new InvalidDataException("Native source identity, financial basis, availability or registration is inconsistent.");
}
var datasetId = MlContentIdentity.Compute(model.TrainingInputs.Select(input => input.Sha256).ToArray());
var planPath = args[3] + ".plan.json";
await using (var stream = new FileStream(planPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
{
    await JsonSerializer.SerializeAsync(stream, new
    {
        protocolCommit = args[4], protocolSha256 = Convert.ToHexString(SHA256.HashData(rawProtocol)),
        sourceArtifactId = artifact.Id, datasetId,
        sourceDatabaseSha256 = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(args[1]))),
        startedAt = DateTimeOffset.UtcNow, temporalMode = "HistoricalReconstruction", predictiveValidation = "NotEstablished"
    }, options);
}
await WalkForwardStudy.RunAsync(settings, model.TrainingInputs.Select(input => input.Series).ToArray(), datasetId, args[3]);
