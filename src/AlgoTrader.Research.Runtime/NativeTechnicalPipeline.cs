using System.Text.Json;
using AlgoTrader.Application;
using AlgoTrader.MachineLearning;
using AlgoTrader.Technical.ML;

namespace AlgoTrader.HostV6;

public sealed class NativeTechnicalPipeline(NativeTechnicalInputReader inputs, TechnicalTrendTrainer trainer,
    TechnicalTrendAnalysisService analysis, IMlResearchStore models, IMlInferenceStore predictions, TimeProvider clock)
{
    public const string EngineId = "technical-native-v1";
    private readonly SemaphoreSlim _trainingGate = new(1, 1);

    public async Task<MlModelArtifact> TrainAsync(NativeTechnicalTrainingRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Symbols is not { Length: > 0 and <= 32 } || request.Symbols.Any(string.IsNullOrWhiteSpace)
            || request.Symbols.Distinct(StringComparer.OrdinalIgnoreCase).Count() != request.Symbols.Length
            || request.Horizons is not { Length: > 0 and <= 3 } || request.Horizons.Any(protocol => protocol is null)
            || !Enum.IsDefined(request.Algorithm) || request.CalibrationStart <= request.From
            || request.CalibrationStart >= request.ValidationStart || request.ValidationStart >= request.DataThrough
            || request.DataThrough > clock.GetUtcNow())
        {
            throw new ArgumentException("Bounded distinct native assets/horizons and ordered fitting, calibration and validation boundaries are required.");
        }
        foreach (var protocol in request.Horizons)
        {
            protocol.Validate();
            if (protocol.HorizonSessions > 252 || protocol.ClassNames.Count > 5
                || protocol.TrainingOptions.LogisticIterations > 1000 || protocol.TrainingOptions.LightGbmIterations > 1000
                || protocol.TrainingOptions.NumberOfThreads > 4 || protocol.TrainingOptions.NumberOfLeaves > 64)
            {
                throw new ArgumentException("The native manual training profile exceeds its bounded compute budget.");
            }
        }
        var protocols = request.Horizons.Select(protocol => protocol.Freeze()).ToArray();
        if (protocols.Select(protocol => protocol.Name).Distinct().Count() != protocols.Length
            || protocols.Select(protocol => protocol.HorizonSessions).Distinct().Count() != protocols.Length)
        {
            throw new ArgumentException("Native model horizons must be distinct.");
        }
        if (!await _trainingGate.WaitAsync(0, cancellationToken))
        {
            throw new OperationInProgressException("Native technical training is already running.");
        }
        try
        {
            var source = new List<NativeTechnicalInput>();
            var observedThrough = clock.GetUtcNow();
            foreach (var symbol in request.Symbols)
            {
                source.Add(await inputs.ReadAsync(symbol, request.From, request.DataThrough, request.TemporalMode, cancellationToken, observedThrough));
            }
            if (source.Select(input => input.CloseConvention).Distinct(StringComparer.Ordinal).Count() != 1)
            {
                throw new InvalidDataException("Training assets require a common financial closing-price convention.");
            }
            var fitted = new List<TechnicalTrendModel>();
            foreach (var protocol in protocols)
            {
                cancellationToken.ThrowIfCancellationRequested();
                TechnicalMlSeries? benchmark = null;
                if (protocol.BenchmarkSymbol is not null)
                {
                    benchmark = source.SingleOrDefault(input => input.Series.Symbol == protocol.BenchmarkSymbol)?.Series
                        ?? throw new ArgumentException("Benchmark training requires the explicit benchmark in the requested native asset set.");
                }
                var rows = source.Where(input => input.Series.Symbol != protocol.BenchmarkSymbol)
                    .SelectMany(input => TechnicalMlDataset.Build(input.Series, protocol.ReturnProtocol, benchmark)).ToArray();
                var split = TechnicalMlSplit.Create(rows, request.CalibrationStart, request.ValidationStart,
                    request.DataThrough, clock.GetUtcNow());
                fitted.Add(trainer.Train(split, protocol, request.Algorithm, MlContentIdentity.Compute(source.Select(input => input.Sha256).ToArray())));
            }
            var bundle = new NativeTechnicalModel(request, new(protocols, fitted.ToArray()), source.ToArray(), clock.GetUtcNow());
            var artifact = MlModelArtifact.Create(EngineId, TargetId(protocols), TechnicalFeatureBuilder.SchemaId,
                fitted.Max(model => model.CalibrationKnowledgeThrough), JsonSerializer.SerializeToUtf8Bytes(bundle));
            if (artifact.Payload.Length > 32000000)
            {
                throw new ArgumentException("The native model evidence exceeds the bounded storage profile.");
            }
            await models.InitializeAsync(cancellationToken);
            await models.StageCandidateAsync(artifact, clock.GetUtcNow(), cancellationToken);
            return artifact;
        }
        finally
        {
            _trainingGate.Release();
        }
    }

    public async Task<NativeTechnicalModel> ReadModelAsync(string artifactId, CancellationToken cancellationToken)
    {
        await models.InitializeAsync(cancellationToken);
        var artifact = await models.ReadArtifactAsync(artifactId, cancellationToken)
            ?? throw new KeyNotFoundException("The explicit native technical model artifact is absent.");
        var bundle = JsonSerializer.Deserialize<NativeTechnicalModel>(artifact.Payload)
            ?? throw new InvalidDataException("The native model payload is absent.");
        if (artifact.EngineId != EngineId || artifact.SchemaId != TechnicalFeatureBuilder.SchemaId
            || artifact.TargetId != TargetId(bundle.ModelSet.Horizons) || bundle.ModelSet.Models.Length == 0
            || bundle.ModelSet.Models.Any(model => model.Id != TechnicalTrendModel.ComputeId(model))
            || artifact.KnowledgeThrough != bundle.ModelSet.Models.Max(model => model.CalibrationKnowledgeThrough)
            || bundle.PredictiveValidation != "NotEstablished" || bundle.Usage != "ResearchOnly")
        {
            throw new InvalidDataException("Native model ownership, schema, target or identity is inconsistent.");
        }
        return bundle;
    }

    public async Task<NativeTechnicalPrediction> PredictAsync(NativeTechnicalPredictionRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var requestHash = MlContentIdentity.Compute(request);
        new MlInferenceRecord(EngineId, request.RequestId, requestHash, clock.GetUtcNow(), "{}").Validate();
        var previous = await predictions.ReadAsync(request.RequestId, cancellationToken);
        if (previous is not null)
        {
            if (previous.RequestSha256 != requestHash)
            {
                throw new InvalidOperationException("The request ID is bound to different inference parameters.");
            }
            return Decode(previous);
        }
        var bundle = await ReadModelAsync(request.ModelArtifactId, cancellationToken);
        if (bundle.RecordedAt > request.DecisionAt)
        {
            throw new ArgumentException("The native model was not stored by the requested decision instant.");
        }
        var input = await inputs.ReadAsync(request.Symbol, request.From, request.DecisionAt, request.TemporalMode, cancellationToken);
        if (bundle.TrainingInputs.Any(training => training.CloseConvention != input.CloseConvention))
        {
            throw new InvalidDataException("Inference closing-price convention differs from the retained training contract.");
        }
        var features = TechnicalFeatureBuilder.Build(input.Series)[^1];
        var forecast = analysis.Analyze(bundle.ModelSet, input.Series, features.AsOf);
        var prediction = new NativeTechnicalPrediction(request.RequestId, requestHash, request.ModelArtifactId,
            clock.GetUtcNow(), request, bundle.Request.TemporalMode, input, features, forecast);
        var record = new MlInferenceRecord(EngineId, request.RequestId, requestHash, prediction.RecordedAt, JsonSerializer.Serialize(prediction));
        return Decode(await predictions.SaveAsync(record, cancellationToken));
    }

    public async Task<NativeTechnicalPrediction?> ReadPredictionAsync(string requestId, CancellationToken cancellationToken)
    {
        var record = await predictions.ReadAsync(requestId, cancellationToken);
        return record is null ? null : Decode(record);
    }

    private static string TargetId(TechnicalTrendProtocol[] protocols) => MlContentIdentity.Compute(protocols.Select(protocol => protocol.TargetId).ToArray());

    private static NativeTechnicalPrediction Decode(MlInferenceRecord record)
    {
        var prediction = JsonSerializer.Deserialize<NativeTechnicalPrediction>(record.PayloadJson)
            ?? throw new InvalidDataException("Native inference payload is absent.");
        if (prediction.RequestId != record.RequestId || prediction.RequestSha256 != record.RequestSha256
            || prediction.RecordedAt != record.RecordedAt || prediction.Usage != "ResearchOnly"
            || MlContentIdentity.Compute(prediction.Request) != record.RequestSha256
            || prediction.Request.ModelArtifactId != prediction.ModelArtifactId
            || prediction.Input.Sha256 != MlContentIdentity.Compute(prediction.Input with
            {
                Sha256 = string.Empty
            }))
        {
            throw new InvalidDataException("Native inference envelope differs from its stored identity.");
        }
        return prediction;
    }
}
