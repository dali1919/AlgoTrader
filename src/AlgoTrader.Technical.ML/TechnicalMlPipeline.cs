using System.Text.Json;
using AlgoTrader.MachineLearning;

namespace AlgoTrader.Technical.ML;

public sealed class TechnicalMlPipeline(IMlResearchStore store, ITechnicalMlPredictor predictor) : ITechnicalMlPipeline
{
    public async Task<TechnicalMlPipelineResult> RunAsync(TechnicalMlCampaignRequest request,
        string newOutputDirectory, MlPromotionPolicy? promotionPolicy = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await store.InitializeAsync(cancellationToken);
        var state = await store.ReadRegistryAsync(cancellationToken);
        if (!MlRetrainingSchedule.IsDue(request.EvaluationCutoff, state.LastAttemptAt))
        {
            return new("NotDue", state.CandidateId, state.CurrentId, 0, null);
        }
        var recordedAt = DateTimeOffset.UtcNow;
        if (request.EvaluationCutoff > recordedAt)
        {
            throw new ArgumentException("A research run cannot claim future source availability.");
        }
        var policy = promotionPolicy ?? new MlPromotionPolicy();
        policy.Validate();
        var planPath = Path.GetFullPath(newOutputDirectory) + ".plan.json";
        await using (var plan = new FileStream(planPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true))
        {
            await JsonSerializer.SerializeAsync(plan, new
            {
                RequestSha256 = MlContentIdentity.Compute(request),
                Policy = policy,
                DeclaredChallenger = TechnicalMlAlgorithm.LightGbm,
                FeatureSchema = TechnicalFeatureBuilder.SchemaId,
                RecordedAt = recordedAt,
                TemporalMode = "HistoricalReconstruction"
            }, cancellationToken: cancellationToken);
        }
        // Restrict source knowledge before feature materialization; labels stay outside the feature store.
        var frozen = request with
        {
            Series = request.Series.Select(series => series with { Bars = series.Bars.Where(bar => bar.AvailableAt <= request.EvaluationCutoff).ToArray() }).ToArray(),
            Benchmark = request.Benchmark is null ? null : request.Benchmark with
            {
                Bars = request.Benchmark.Bars.Where(bar => bar.AvailableAt <= request.EvaluationCutoff).ToArray()
            }
        };
        var count = 0;
        var storedFeatures = new Dictionary<string, TechnicalFeatureFrame[]>(StringComparer.Ordinal);
        foreach (var series in frozen.Series)
        {
            var materialized = new List<TechnicalFeatureFrame>();
            foreach (var frame in TechnicalFeatureBuilder.Build(series))
            {
                var snapshot = MlFeatureSnapshot.Create("technical", frame.Symbol, frame.AsOf, recordedAt,
                    TechnicalFeatureBuilder.SchemaId, frame.SourceSha256, frame.Features);
                await store.SaveFeaturesAsync(snapshot, cancellationToken);
                var restored = await store.ReadFeaturesAsync(snapshot.Id, recordedAt, cancellationToken)
                    ?? throw new InvalidDataException("Materialized features are unavailable at this recording cutoff.");
                restored.Validate();
                if (restored.Id != snapshot.Id)
                {
                    throw new InvalidDataException("Materialized feature identity differs from the frozen source.");
                }
                materialized.Add(new(restored.Symbol, restored.AsOf, restored.Values, restored.SourceSha256));
                count++;
            }
            storedFeatures.Add(series.Symbol, materialized.ToArray());
        }
        await TechnicalMlCampaign.RunWithStoredFeaturesAsync(frozen, newOutputDirectory, storedFeatures, cancellationToken);
        // LightGBM is the declared challenger; outer-test outcomes never select between algorithms.
        var fold = frozen.Folds.MaxBy(value => value.TestStart) ?? throw new ArgumentException("A declared fold is required.");
        var modelFile = Path.Combine(newOutputDirectory, fold.Id + "-LightGbm.model.json");
        var model = JsonSerializer.Deserialize<TechnicalMlModel>(await File.ReadAllTextAsync(modelFile, cancellationToken))
            ?? throw new InvalidDataException("Candidate model is missing.");
        var artifact = MlModelArtifact.Create("technical", model.Protocol.TargetId, TechnicalFeatureBuilder.SchemaId,
            model.CalibrationKnowledgeThrough, JsonSerializer.SerializeToUtf8Bytes(model));
        await store.StageCandidateAsync(artifact, frozen.EvaluationCutoff, cancellationToken);
        var rows = frozen.Series.SelectMany(series => TechnicalMlDataset.BuildWithFeatures(series, frozen.Protocol, storedFeatures[series.Symbol], frozen.Benchmark)).ToArray();
        var split = TechnicalMlSplit.Create(rows, fold.CalibrationStart, fold.TestStart, fold.TestEnd, frozen.EvaluationCutoff);
        var candidateProbabilities = predictor.PredictMany(model, split.Test);
        MlModelArtifact? current = null;
        double[]? currentProbabilities = null;
        if (state.CurrentId is not null)
        {
            current = await store.ReadArtifactAsync(state.CurrentId, cancellationToken)
                ?? throw new InvalidDataException("Current model artifact is missing.");
            if (current.TargetId != artifact.TargetId || current.SchemaId != artifact.SchemaId || split.Test.Any(row => row.AsOf <= current.KnowledgeThrough))
            {
                var incompatible = new TechnicalMlPipelineResult("CandidateRetainedCurrentNotComparable", artifact.Id, state.CurrentId, count, null);
                await SaveResultAsync(newOutputDirectory, incompatible, cancellationToken);
                return incompatible;
            }
            var prior = JsonSerializer.Deserialize<TechnicalMlModel>(current.Payload) ?? throw new InvalidDataException("Current model payload is empty.");
            currentProbabilities = predictor.PredictMany(prior, split.Test);
        }
        var assetFrequency = split.Train.GroupBy(row => row.Symbol).ToDictionary(group => group.Key, group => group.Average(row => row.Label == true ? 1.0 : 0.0));
        var points = split.Test.Select((row, index) => new MlValidationPoint(row.Symbol, row.AsOf, row.LabelEndAt!.Value,
            row.Label!.Value, candidateProbabilities[index], assetFrequency.GetValueOrDefault(row.Symbol, model.TrainingPrevalence), currentProbabilities?[index])).ToArray();
        var decision = MlValidation.Compare(artifact, current, points, frozen.EvaluationCutoff, policy);
        await File.WriteAllTextAsync(Path.Combine(newOutputDirectory, "promotion-evidence.json"), JsonSerializer.Serialize(new
        {
            Policy = policy,
            Decision = decision,
            Points = points
        }), cancellationToken);
        if (decision.Approved)
        {
            await store.PromoteAsync(decision, state.CurrentId, frozen.EvaluationCutoff, cancellationToken);
        }
        var result = new TechnicalMlPipelineResult(decision.Approved ? "ResearchCurrentPromoted" : "CandidateRetainedValidationFailed",
            artifact.Id, decision.Approved ? artifact.Id : state.CurrentId, count, decision);
        await SaveResultAsync(newOutputDirectory, result, cancellationToken);
        return result;
    }

    private static Task SaveResultAsync(string directory, TechnicalMlPipelineResult result, CancellationToken cancellationToken) =>
        File.WriteAllTextAsync(Path.Combine(directory, "pipeline.json"), JsonSerializer.Serialize(result), cancellationToken);
}
