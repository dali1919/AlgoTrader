using System.Text.Json;
using AlgoTrader.MachineLearning;

namespace AlgoTrader.Technical.ML;

public static class TechnicalTrendCampaign
{
    public static async Task RunAsync(TechnicalTrendCampaignRequest request, string outputDirectory,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        request = JsonSerializer.Deserialize<TechnicalTrendCampaignRequest>(JsonSerializer.Serialize(request))
            ?? throw new ArgumentException("A complete campaign configuration is required.");
        var protocols = TechnicalTrendProtocol.ValidateHorizons(request.Horizons);
        var algorithms = request.Algorithms ?? Enum.GetValues<TechnicalMlAlgorithm>();
        var externalSeries = request.EvaluationSeries ?? [];
        if (Directory.Exists(outputDirectory) || File.Exists(outputDirectory) || request.Series is null || request.Series.Length == 0
            || request.Series.Any(series => series is null) || request.Folds is null || request.Folds.Length == 0
            || algorithms.Length == 0 || algorithms.Any(algorithm => !Enum.IsDefined(algorithm))
            || algorithms.Distinct().Count() != algorithms.Length || !algorithms.Contains(request.ForecastAlgorithm)
            || request.EvaluationCutoff > DateTimeOffset.UtcNow || string.IsNullOrWhiteSpace(request.DatasetVersion)
            || request.Series.Select(series => series.Symbol).Distinct(StringComparer.Ordinal).Count() != request.Series.Length
            || request.Folds.Any(fold => fold is null || string.IsNullOrWhiteSpace(fold.Id)
                || fold.Id.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-'))
            || request.Folds.Select(fold => fold.Id).Distinct(StringComparer.Ordinal).Count() != request.Folds.Length
            || externalSeries.Any(series => series is null)
            || externalSeries.Select(series => series.Symbol).Distinct(StringComparer.Ordinal).Count() != externalSeries.Length
            || externalSeries.Any(series => request.Series.Any(training => training.Symbol == series.Symbol))
            || request.Folds.OrderBy(fold => fold.TestStart).Zip(request.Folds.OrderBy(fold => fold.TestStart).Skip(1))
                .Any(pair => pair.First.TestEnd > pair.Second.TestStart))
        {
            throw new ArgumentException("A new output path, complete horizons, unique instruments and safe nonoverlapping folds are required.");
        }
        var forecastFoldId = request.ForecastFoldId ?? request.Folds.MaxBy(fold => fold.TestStart)!.Id;
        if (!request.Folds.Any(fold => fold.Id == forecastFoldId))
        {
            throw new ArgumentException("The predeclared forecast fold must exist.");
        }
        cancellationToken.ThrowIfCancellationRequested();
        var json = new JsonSerializerOptions { WriteIndented = true };
        // Exclusive plan creation prevents concurrent runs from sharing or overwriting an experiment.
        await using (var plan = new FileStream(outputDirectory + ".plan.json", FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            await JsonSerializer.SerializeAsync(plan, new
            {
                Request = request,
                RequestSha256 = MlContentIdentity.Compute(request),
                FeatureSchema = TechnicalFeatureBuilder.SchemaId,
                SelectedAlgorithm = request.ForecastAlgorithm.ToString(),
                ForecastFoldId = forecastFoldId,
                EffectiveHorizons = protocols.Select(protocol => protocol.Freeze()).ToArray(),
                Calibration = "IndependentBoundedInverseTemperature-v1"
            }, json, cancellationToken);
        }
        Directory.CreateDirectory(outputDirectory);
        TechnicalMlSeries Prefix(TechnicalMlSeries series) => series with
        {
            Bars = series.Bars.Where(bar => bar.AvailableAt <= request.EvaluationCutoff).ToArray()
        };
        var series = request.Series.Select(Prefix).ToArray();
        var benchmark = request.Benchmark is null ? null : Prefix(request.Benchmark);
        var external = externalSeries.Select(Prefix).ToArray();
        var frames = series.ToDictionary(item => item.Symbol, TechnicalFeatureBuilder.Build);
        var externalFrames = external.ToDictionary(item => item.Symbol, TechnicalFeatureBuilder.Build);
        var evaluations = new List<TechnicalTrendEvaluation>();
        var externalEvaluations = new List<TechnicalTrendEvaluation>();
        var selected = new List<TechnicalTrendModel>();
        var selectionDecisions = new List<object>();
        await using var observations = new StreamWriter(new FileStream(Path.Combine(outputDirectory, "observations.jsonl"),
            FileMode.CreateNew, FileAccess.Write, FileShare.None));
        async Task RecordAsync(TechnicalTrendModel model, TechnicalMlRow[] rows, string fold, string cohort)
        {
            var variants = new TechnicalTrendPredictor().PredictVariants(model, rows);
            for (var index = 0; index < rows.Length; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var row = rows[index];
                var observation = new TechnicalTrendObservation(row.Symbol, row.AsOf, row.LabelEndAt!.Value,
                    model.Protocol.Classify(row.ForwardReturn!.Value), variants[index].Selected,
                    model.AssetTrainingFrequencies.GetValueOrDefault(row.Symbol) ?? model.TrainingFrequencies,
                    model.Protocol.Name, model.Protocol.HorizonSessions, model.Protocol.TargetId, model.Id, fold,
                    model.Algorithm.ToString(), cohort, model.CalibrationKnowledgeThrough,
                    variants[index].Raw, variants[index].Calibrated, variants[index].Mode, model.DescribeCalibration());
                await observations.WriteLineAsync(JsonSerializer.Serialize(observation).AsMemory(), cancellationToken);
            }
        }
        foreach (var protocol in protocols)
        {
            var rows = series.SelectMany(item => TechnicalMlDataset.BuildWithFeatures(item, protocol.ReturnProtocol, frames[item.Symbol], benchmark)).ToArray();
            var externalRows = external.SelectMany(item => TechnicalMlDataset.BuildWithFeatures(item, protocol.ReturnProtocol,
                externalFrames[item.Symbol], benchmark)).ToArray();
            foreach (var fold in request.Folds.OrderBy(fold => fold.TestStart))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var split = TechnicalMlSplit.Create(rows, fold.CalibrationStart, fold.TestStart, fold.TestEnd, request.EvaluationCutoff);
                foreach (var algorithm in algorithms)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var model = new TechnicalTrendTrainer().Train(split, protocol, algorithm, request.DatasetVersion);
                    selectionDecisions.Add(new
                    {
                        Horizon = protocol.Name,
                        Fold = fold.Id,
                        Algorithm = algorithm.ToString(),
                        ModelId = model.Id,
                        Decision = model.Selection
                    });
                    var path = Path.Combine(outputDirectory, protocol.Name + "-" + fold.Id + "-" + algorithm + ".model.json");
                    await File.WriteAllTextAsync(path, JsonSerializer.Serialize(model, json), cancellationToken);
                    var restored = JsonSerializer.Deserialize<TechnicalTrendModel>(await File.ReadAllTextAsync(path, cancellationToken))
                        ?? throw new InvalidDataException("The issued multiclass artifact could not be reopened.");
                    evaluations.Add(TechnicalTrendEvaluation.Evaluate(restored, split.Test, new TechnicalTrendPredictor(), fold.Id, request.EvaluationCutoff));
                    await RecordAsync(restored, split.Test, fold.Id, "Development");
                    if (external.Length > 0)
                    {
                        // External instruments enter scoring only; neither classifier nor calibrator sees them.
                        var externalTest = TechnicalMlSplit.Create(externalRows, fold.CalibrationStart, fold.TestStart,
                            fold.TestEnd, request.EvaluationCutoff).Test;
                        externalEvaluations.Add(TechnicalTrendEvaluation.Evaluate(restored, externalTest,
                            new TechnicalTrendPredictor(), fold.Id, request.EvaluationCutoff));
                        await RecordAsync(restored, externalTest, fold.Id, "ExternalAsset");
                    }
                    if (algorithm == request.ForecastAlgorithm && fold.Id == forecastFoldId)
                    {
                        selected.Add(restored);
                    }
                }
            }
        }
        await File.WriteAllTextAsync(Path.Combine(outputDirectory, "report.json"), JsonSerializer.Serialize(new
        {
            PredictiveValidation = "NotEstablished",
            Status = "ResearchCandidatesOnly",
            TemporalMode = "RetrospectiveReconstructionNotProspectivelyRegistered",
            Baseline = "PastPerAssetClassFrequenciesWithGlobalFallbackForUnseenAssets",
            Horizons = protocols,
            Results = evaluations,
            ExternalResults = externalEvaluations,
            ExternalAssetsUsedForTraining = false,
            ObservationSchema = "TechnicalTrendObservation-v2",
            SelectionDecisions = selectionDecisions
        }, json), cancellationToken);
        // The forecast algorithm/fold are fixed before scoring; test metrics never select them.
        await File.WriteAllTextAsync(Path.Combine(outputDirectory, "modelset.json"),
            JsonSerializer.Serialize(new TechnicalTrendModelSet(protocols, selected.ToArray()), json), cancellationToken);
    }
}

