using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using AlgoTrader.Ensemble.ML;
using AlgoTrader.Fundamental.Features;
using AlgoTrader.Fundamental.ML;
using AlgoTrader.MachineLearning;
using AlgoTrader.Technical.ML;

namespace AlgoTrader.Fundamental.Research;

public static class LearnedFusionStudy
{
    private static readonly JsonSerializerOptions Json = CreateJson();

    public static async Task RunAsync(string baseStudy, LearnedEnsembleOptions options, string output,
        CancellationToken cancellationToken = default)
    {
        options.Validate();
        if (Directory.Exists(output))
        {
            throw new IOException("A new learned-fusion output directory is required.");
        }
        var planBytes = await File.ReadAllBytesAsync(Path.Combine(baseStudy, "plan.json"), cancellationToken);
        var observationBytes = await File.ReadAllBytesAsync(Path.Combine(baseStudy, "observations.json"), cancellationToken);
        using var basePlan = JsonDocument.Parse(planBytes);
        var request = basePlan.RootElement.GetProperty("Request").Deserialize<FundamentalStudyRequest>(Json)
            ?? throw new InvalidDataException("The frozen base-study request is missing.");
        request.Validate();
        var observations = JsonSerializer.Deserialize<FundamentalStudyObservation[]>(observationBytes, Json)
            ?? throw new InvalidDataException("Paired base predictions are missing.");
        Directory.CreateDirectory(output);
        await SaveAsync(Path.Combine(output, "plan.json"), new
        {
            Version = "learned-fusion-v1",
            Options = options,
            BasePlanHash = Convert.ToHexString(SHA256.HashData(planBytes)),
            BaseObservationsHash = Convert.ToHexString(SHA256.HashData(observationBytes)),
            request.DevelopmentSymbols,
            request.ExternalSymbols,
            History = "ExpandingDevelopmentOofSelectionRows;LatestEligibleProducerPerAssetDate",
            Calibration = "ChronologicalTailWithLabelMaturityPurge",
            Features = "TechnicalAndFundamentalLogProbabilityRatios;TrainingOnlyNormalization",
            Fallback = "TechnicalOnlyWhenMetaSupportInsufficient",
            PredictiveValidation = "NotEstablished",
            RegisteredAt = DateTimeOffset.UtcNow
        }, cancellationToken);
        // Verify actual native test forecasts first; an arbitrary edited JSON forecast cannot become training evidence.
        await FundamentalStudyReplay.VerifyAsync(baseStudy, request.PriceSeriesPath, cancellationToken);
        var marketBytes = await File.ReadAllBytesAsync(request.PriceSeriesPath, cancellationToken);
        var series = JsonSerializer.Deserialize<TechnicalMlSeries[]>(marketBytes, Json)!;
        var snapshots = JsonSerializer.Deserialize<FundamentalFeatureSnapshot[]>(
            await File.ReadAllTextAsync(Path.Combine(baseStudy, "feature-snapshots.json"), cancellationToken), Json)!;
        foreach (var snapshot in snapshots)
        {
            snapshot.Validate();
        }
        var features = snapshots.ToDictionary(snapshot => (snapshot.Symbol, snapshot.DecisionAt));
        var results = new List<LearnedFusionObservation>();
        var statuses = new List<object>();
        var maximumReplayError = 0.0;
        var singleReplayRows = 0;
        foreach (var horizon in request.Horizons)
        {
            var histories = Array.Empty<EnsembleValidationRow>();
            var market = series.Where(item => request.DevelopmentSymbols.Contains(item.Symbol))
                .SelectMany(item => TechnicalMlDataset.Build(item, horizon.ReturnProtocol))
                .ToDictionary(row => (row.Symbol, row.AsOf));
            foreach (var fold in request.Folds.OrderBy(item => item.TestStart))
            {
                var outerRows = observations.Where(row => row.Horizon == horizon.Name && row.Fold == fold.Id).ToArray();
                if (outerRows.Length == 0)
                {
                    statuses.Add(new
                    {
                        Horizon = horizon.Name,
                        Fold = fold.Id,
                        Status = "BaseStudyUnsupported"
                    });
                    continue;
                }
                var source = Path.Combine(baseStudy, horizon.Name + "-" + fold.Id);
                var directory = Path.Combine(output, horizon.Name + "-" + fold.Id);
                Directory.CreateDirectory(directory);
                var technical = JsonSerializer.Deserialize<TechnicalTrendModel>(await File.ReadAllTextAsync(Path.Combine(source, "technical.model.json"), cancellationToken), Json)!;
                var fundamental = JsonSerializer.Deserialize<FundamentalModelArtifact>(await File.ReadAllTextAsync(Path.Combine(source, "fundamental.model.json"), cancellationToken), Json)!;
                var oof = JsonSerializer.Deserialize<EnsembleValidationRow[]>(await File.ReadAllTextAsync(Path.Combine(source, "weight-selection.json"), cancellationToken), Json)!;
                await VerifyRetainedOofAsync(source, oof, market, features, request.DevelopmentSymbols, fold.TestStart, cancellationToken);
                histories = LearnedOofHistory.Merge(histories, oof, fold.TestStart, request.DevelopmentSymbols);
                if (fold.IsOofHistoryOnly)
                {
                    continue;
                }
                await SaveAsync(Path.Combine(directory, "meta-inputs.json"), histories, cancellationToken);
                LearnedEnsembleModel? model = null;
                string? reason = null;
                try
                {
                    model = new LearnedEnsembleTrainer().Train(histories, options, fold.TestStart, request.DevelopmentSymbols);
                }
                catch (ArgumentException exception) when (exception.Message is "InsufficientPurgedMetaTrainingOrCalibrationSupport"
                    or "Independent chronological meta-training and calibration are required.")
                {
                    reason = exception.Message;
                }
                if (model is not null)
                {
                    await SaveAsync(Path.Combine(directory, "learned-ensemble.model.json"), model, cancellationToken);
                    model = JsonSerializer.Deserialize<LearnedEnsembleModel>(await File.ReadAllTextAsync(Path.Combine(directory, "learned-ensemble.model.json"), cancellationToken), Json)!;
                    await SaveAsync(Path.Combine(directory, "coefficients.json"), new
                    {
                        model.ClassOrder,
                        model.FeatureNames,
                        model.Coefficients,
                        model.Biases,
                        model.InverseTemperature,
                        Scale = "CoefficientsOnTrainingStandardizedLogRatiosNotCausalImportance"
                    }, cancellationToken);
                }
                var predictor = new LearnedEnsemblePredictor();
                var technicalSignals = outerRows.Select(row => new MulticlassEngineSignal("Technical", row.TechnicalModelId,
                    row.Symbol, row.TargetId, horizon.HorizonSessions, horizon.Currency, horizon.ClassNames.ToArray(),
                    row.DecisionAt, technical.CalibrationKnowledgeThrough, row.Technical)).ToArray();
                var fundamentalSignals = outerRows.Select((row, index) => technicalSignals[index] with
                {
                    Engine = "Fundamental",
                    ModelId = row.FundamentalModelId,
                    KnowledgeThrough = fundamental.CalibrationKnowledgeThrough,
                    Probabilities = row.Fundamental
                }).ToArray();
                var predictions = model is null ? null : predictor.PredictMany(model, technicalSignals, fundamentalSignals);
                var replayPredictions = model is null ? null : predictor.PredictMany(
                    JsonSerializer.Deserialize<LearnedEnsembleModel>(await File.ReadAllTextAsync(Path.Combine(directory, "learned-ensemble.model.json"), cancellationToken), Json)!,
                    technicalSignals, fundamentalSignals);
                for (var index = 0; index < outerRows.Length; index++)
                {
                    var row = outerRows[index];
                    var prediction = predictions?[index];
                    if (prediction is not null)
                    {
                        maximumReplayError = Math.Max(maximumReplayError,
                            replayPredictions![index].Probabilities.Zip(prediction.Probabilities, (left, right) => Math.Abs(left - right)).Max());
                        // Also compare against the original single-row native path.
                        if (index % 125 == 0 || index == outerRows.Length - 1)
                        {
                            var single = predictor.Predict(model!, technicalSignals[index], fundamentalSignals[index]);
                            maximumReplayError = Math.Max(maximumReplayError,
                                single.Probabilities.Zip(prediction.Probabilities, (left, right) => Math.Abs(left - right)).Max());
                            singleReplayRows++;
                        }
                    }
                    results.Add(new(row.Symbol, row.DecisionAt, row.Horizon, horizon.HorizonSessions, row.Fold, row.Cohort,
                        row.TargetId, row.Class, row.Technical, row.Fundamental, row.Combined,
                        prediction?.Probabilities ?? row.Technical.ToArray(), prediction?.RawProbabilities,
                        prediction?.Mode ?? "TechnicalOnlyInsufficientMetaSupport", model?.Id, reason));
                }
                statuses.Add(new
                {
                    Horizon = horizon.Name,
                    Fold = fold.Id,
                    Status = model is null ? "TechnicalFallback" : "LearnedFusion",
                    OofRows = histories.Length,
                    TrainingRows = model?.TrainingRows,
                    CalibrationRows = model?.CalibrationRows,
                    PurgedRows = model?.PurgedRows,
                    Reason = reason
                });
                Console.WriteLine($"{horizon.Name}/{fold.Id}: {(model is null ? "TechnicalFallback" : "LearnedFusion")}, {histories.Length} OOF rows");
            }
        }
        await SaveAsync(Path.Combine(output, "observations.json"), results, cancellationToken);
        await SaveAsync(Path.Combine(output, "status.json"), statuses, cancellationToken);
        var summaries = results.GroupBy(row => (row.Horizon, row.Cohort)).Select(group =>
        {
            ProbabilityMetrics Metrics(Func<LearnedFusionObservation, double[]> selector)
            {
                var dates = group.GroupBy(row => row.DecisionAt).Select(date => ProbabilityMetrics.Compute(
                    date.Select(selector).ToArray(), date.Select(row => row.Class).ToArray())).ToArray();
                return new(group.Count(), dates.Average(date => date.LogLoss), dates.Average(date => date.Brier), dates.Average(date => date.Accuracy));
            }
            var technical = Metrics(row => row.Technical);
            var grid = Metrics(row => row.Grid);
            var learned = Metrics(row => row.Learned);
            return new
            {
                group.Key.Horizon,
                group.Key.Cohort,
                Rows = group.Count(),
                LearnedRows = group.Count(row => row.Mode == "LearnedFusion"),
                Technical = technical,
                Fundamental = Metrics(row => row.Fundamental),
                Grid = grid,
                Learned = learned,
                RelativeLogLossGainVsTechnical = 1 - learned.LogLoss / technical.LogLoss,
                RelativeBrierGainVsTechnical = 1 - learned.Brier / technical.Brier,
                RelativeLogLossGainVsGrid = 1 - learned.LogLoss / grid.LogLoss,
                RelativeBrierGainVsGrid = 1 - learned.Brier / grid.Brier,
                PredictiveValidation = "NotEstablished"
            };
        }).ToArray();
        await SaveAsync(Path.Combine(output, "summary.json"), summaries, cancellationToken);
        await SaveAsync(Path.Combine(output, "replay-verification.json"), new
        {
            CheckedRows = results.Count(row => row.Mode == "LearnedFusion"),
            MaximumProbabilityError = maximumReplayError,
            LegacySingleCheckedRows = singleReplayRows,
            Status = "VerifiedNativeMetaReplay",
            PredictiveValidation = "NotEstablished"
        }, cancellationToken);
    }

    internal static async Task VerifyRetainedOofAsync(string source, EnsembleValidationRow[] rows,
        Dictionary<(string Symbol, DateTimeOffset AsOf), TechnicalMlRow> market,
        Dictionary<(string Symbol, DateTimeOffset AsOf), FundamentalFeatureSnapshot> features,
        string[] developmentSymbols, DateTimeOffset testStart, CancellationToken cancellationToken)
    {
        var prefix = File.Exists(Path.Combine(source, "oof-technical.model.json")) ? "oof-" : string.Empty;
        var technical = JsonSerializer.Deserialize<TechnicalTrendModel>(await File.ReadAllTextAsync(
            Path.Combine(source, prefix + "technical.model.json"), cancellationToken), Json)!;
        var fundamental = JsonSerializer.Deserialize<FundamentalModelArtifact>(await File.ReadAllTextAsync(
            Path.Combine(source, prefix + "fundamental.model.json"), cancellationToken), Json)!;
        VerifyOof(rows, technical, fundamental, market, features, developmentSymbols, testStart);
    }

    internal static void VerifyOof(EnsembleValidationRow[] rows, TechnicalTrendModel technical, FundamentalModelArtifact fundamental,
        Dictionary<(string Symbol, DateTimeOffset AsOf), TechnicalMlRow> market,
        Dictionary<(string Symbol, DateTimeOffset AsOf), FundamentalFeatureSnapshot> features,
        string[] developmentSymbols, DateTimeOffset testStart)
    {
        var priceRows = rows.Select(row => market[(row.Technical.Symbol, row.Technical.DecisionAt)]).ToArray();
        var technicalPredictions = new TechnicalTrendPredictor().PredictMany(technical, priceRows);
        var fundamentalPredictions = new FundamentalPredictor().PredictMany(fundamental,
            rows.Select(row => features[(row.Technical.Symbol, row.Technical.DecisionAt)]).ToArray());
        for (var index = 0; index < rows.Length; index++)
        {
            var row = rows[index];
            LearnedEnsembleFeatures.Build(row.Technical, row.Fundamental, 1e-12);
            if (!developmentSymbols.Contains(row.Technical.Symbol) || row.LabelAvailableAt >= testStart
                || row.Technical.ModelId != technical.Id || row.Fundamental.ModelId != fundamental.Id
                || row.Technical.KnowledgeThrough != technical.CalibrationKnowledgeThrough
                || row.Fundamental.KnowledgeThrough != fundamental.CalibrationKnowledgeThrough
                || row.Technical.TargetId != technical.Protocol.TargetId || row.Technical.Currency != technical.Protocol.Currency
                || row.Technical.HorizonSessions != technical.Protocol.HorizonSessions || !row.Technical.ClassOrder.SequenceEqual(technical.Protocol.ClassNames)
                || row.Class != technical.Protocol.Classify(priceRows[index].ForwardReturn!.Value)
                || row.LabelAvailableAt != priceRows[index].LabelEndAt
                || row.Technical.Probabilities.Zip(technicalPredictions[index], (left, right) => Math.Abs(left - right)).Any(error => error > 1e-10)
                || row.Fundamental.Probabilities.Zip(fundamentalPredictions[index].Signal.Probabilities, (left, right) => Math.Abs(left - right)).Any(error => error > 1e-10))
            {
                throw new InvalidDataException("Retained OOF probabilities, labels or producer metadata do not replay natively.");
            }
        }
    }

    private static async Task SaveAsync<T>(string path, T value, CancellationToken cancellationToken)
        => await File.WriteAllTextAsync(path, JsonSerializer.Serialize(value, Json), cancellationToken);

    private static JsonSerializerOptions CreateJson()
    {
        var options = new JsonSerializerOptions { WriteIndented = true, PropertyNameCaseInsensitive = true };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
