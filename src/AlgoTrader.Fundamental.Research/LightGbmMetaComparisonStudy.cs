using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using AlgoTrader.Ensemble.ML;
using AlgoTrader.Fundamental.Features;
using AlgoTrader.Fundamental.ML;
using AlgoTrader.MachineLearning;
using AlgoTrader.Technical.ML;

namespace AlgoTrader.Fundamental.Research;

public static class LightGbmMetaComparisonStudy
{
    public static async Task RunAsync(string baseStudy, LightGbmMetaOptions options, Dictionary<string, string> assetClasses,
        MetaContextSnapshot[] contextSnapshots, string output, CancellationToken cancellationToken = default)
    {
        options.Validate();
        if (Directory.Exists(output))
        {
            throw new IOException("A new output directory is required; existing research evidence is immutable.");
        }
        var json = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, WriteIndented = true };
        json.Converters.Add(new JsonStringEnumConverter());
        var planBytes = await File.ReadAllBytesAsync(Path.Combine(baseStudy, "plan.json"), cancellationToken);
        using var plan = JsonDocument.Parse(planBytes);
        var request = plan.RootElement.GetProperty("Request").Deserialize<FundamentalStudyRequest>(json)
            ?? throw new InvalidDataException("The retained base campaign is missing.");
        request.Validate();
        var symbols = request.DevelopmentSymbols.Concat(request.ExternalSymbols).ToArray();
        if (symbols.Any(symbol => !assetClasses.TryGetValue(symbol, out var value) || !LightGbmMetaFeatures.AssetClasses.Contains(value))
            || contextSnapshots.GroupBy(row => (row.Symbol, row.DecisionAt)).Any(group => group.Count() > 1))
        {
            throw new ArgumentException("An explicit asset class for every issuer and unique dated context rows are required.");
        }
        await FundamentalStudyReplay.VerifyAsync(baseStudy, request.PriceSeriesPath, cancellationToken);
        var marketBytes = await File.ReadAllBytesAsync(request.PriceSeriesPath, cancellationToken);
        var series = JsonSerializer.Deserialize<TechnicalMlSeries[]>(marketBytes, json)!;
        var featureBytes = await File.ReadAllBytesAsync(Path.Combine(baseStudy, "feature-snapshots.json"), cancellationToken);
        var snapshots = JsonSerializer.Deserialize<FundamentalFeatureSnapshot[]>(featureBytes, json)!;
        foreach (var snapshot in snapshots)
        {
            snapshot.Validate();
        }
        var features = snapshots.ToDictionary(row => (row.Symbol, row.DecisionAt));
        var observationBytes = await File.ReadAllBytesAsync(Path.Combine(baseStudy, "observations.json"), cancellationToken);
        var observations = JsonSerializer.Deserialize<FundamentalStudyObservation[]>(observationBytes, json)!;
        var contexts = contextSnapshots.ToDictionary(row => (row.Symbol, row.DecisionAt), row => row);
        LightGbmMetaInput Input(MulticlassEngineSignal technical, MulticlassEngineSignal fundamental) => new(technical, fundamental,
            assetClasses[technical.Symbol], contexts.GetValueOrDefault((technical.Symbol, technical.DecisionAt))?.Values ?? [], "OutOfSample",
            contexts.GetValueOrDefault((technical.Symbol, technical.DecisionAt))?.Categories);
        Directory.CreateDirectory(output);
        async Task Save(string name, object value) => await File.WriteAllTextAsync(Path.Combine(output, name), JsonSerializer.Serialize(value, json), cancellationToken);
        await Save("plan.json", new
        {
            Version = "LightGbmMetaComparison-v1",
            Options = options,
            AssetClasses = assetClasses,
            BasePlanHash = Convert.ToHexString(SHA256.HashData(planBytes)),
            BaseObservationsHash = Convert.ToHexString(SHA256.HashData(observationBytes)),
            MarketHash = Convert.ToHexString(SHA256.HashData(marketBytes)),
            FeatureHash = Convert.ToHexString(SHA256.HashData(featureBytes)),
            ContextHash = MlContentIdentity.Compute(contextSnapshots),
            ContextRows = contextSnapshots.Length,
            RegisteredAt = DateTimeOffset.UtcNow,
            PredictiveValidation = "NotEstablished",
            PortfolioProfitability = "NotEvaluated",
            Population = "PairedCoveredBaseRows;TechnicalCoverageFallbacksRemainInBaseCampaign"
        });
        await Save("context-snapshots.json", contextSnapshots);
        var results = new List<LearnedFusionObservation>();
        var statuses = new List<object>();
        foreach (var horizon in request.Horizons)
        {
            if (options.OutputTarget is not null && (options.OutputTarget.TargetId != horizon.TargetId
                || options.OutputTarget.HorizonSessions != horizon.HorizonSessions || options.OutputTarget.Currency != horizon.Currency
                || !options.OutputTarget.ClassOrder.SequenceEqual(horizon.ClassNames)))
            {
                throw new ArgumentException("A base campaign's labels cannot be reinterpreted as a different aggregate output target.");
            }
            var history = Array.Empty<EnsembleValidationRow>();
            var market = series.Where(row => request.DevelopmentSymbols.Contains(row.Symbol)).SelectMany(row => TechnicalMlDataset.Build(row, horizon.ReturnProtocol))
                .ToDictionary(row => (row.Symbol, row.AsOf));
            foreach (var fold in request.Folds.OrderBy(row => row.TestStart))
            {
                var test = observations.Where(row => row.Horizon == horizon.Name && row.Fold == fold.Id).ToArray();
                if (test.Length == 0)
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
                var technical = JsonSerializer.Deserialize<TechnicalTrendModel>(await File.ReadAllTextAsync(Path.Combine(source, "technical.model.json"), cancellationToken), json)!;
                var fundamental = JsonSerializer.Deserialize<FundamentalModelArtifact>(await File.ReadAllTextAsync(Path.Combine(source, "fundamental.model.json"), cancellationToken), json)!;
                var oof = JsonSerializer.Deserialize<EnsembleValidationRow[]>(await File.ReadAllTextAsync(Path.Combine(source, "weight-selection.json"), cancellationToken), json)!;
                await LearnedFusionStudy.VerifyRetainedOofAsync(source, oof, market, features, request.DevelopmentSymbols, fold.TestStart, cancellationToken);
                history = LearnedOofHistory.Merge(history, oof, fold.TestStart, request.DevelopmentSymbols);
                if (fold.IsOofHistoryOnly)
                {
                    continue;
                }
                var rows = history.Select(row => new LightGbmMetaRow(Input(row.Technical, row.Fundamental), row.LabelAvailableAt, row.Class)).ToArray();
                var directory = horizon.Name + "-" + fold.Id;
                Directory.CreateDirectory(Path.Combine(output, directory));
                await Save(Path.Combine(directory, "meta-inputs.json"), rows);
                LightGbmMetaModel? model = null;
                string? reason = null;
                try
                {
                    model = new LightGbmMetaTrainer().Train(rows, options, fold.TestStart, request.DevelopmentSymbols);
                }
                catch (ArgumentException exception) when (exception.Message is "InsufficientPurgedMetaTrainingOrCalibrationSupport"
                    or "Configured context lacks training observations; disable that feature or qualify its data.")
                {
                    reason = exception.Message;
                }
                LightGbmMetaPredictor? predictor = null;
                if (model is not null)
                {
                    await Save(Path.Combine(directory, "lightgbm-meta.model.json"), model);
                    model = JsonSerializer.Deserialize<LightGbmMetaModel>(await File.ReadAllTextAsync(Path.Combine(output, directory, "lightgbm-meta.model.json"), cancellationToken), json)!;
                    predictor = new(model);
                }
                foreach (var row in test)
                {
                    var technicalSignal = new MulticlassEngineSignal("Technical", row.TechnicalModelId, row.Symbol, row.TargetId,
                        horizon.HorizonSessions, horizon.Currency, horizon.ClassNames.ToArray(), row.DecisionAt, technical.CalibrationKnowledgeThrough, row.Technical);
                    var fundamentalSignal = technicalSignal with
                    {
                        Engine = "Fundamental",
                        ModelId = row.FundamentalModelId,
                        KnowledgeThrough = fundamental.CalibrationKnowledgeThrough,
                        Probabilities = row.Fundamental
                    };
                    var snapshot = LightGbmMetaFeatures.CreateSnapshot(Input(technicalSignal, fundamentalSignal), options, DateTimeOffset.UtcNow);
                    var prediction = predictor?.Predict(snapshot);
                    results.Add(new(row.Symbol, row.DecisionAt, row.Horizon, horizon.HorizonSessions, row.Fold, row.Cohort, row.TargetId,
                        row.Class, row.Technical, row.Fundamental, row.Combined, prediction?.Probabilities ?? row.Technical,
                        prediction?.RawProbabilities, prediction?.Mode ?? "TechnicalOnlyInsufficientMetaSupport", model?.Id, reason));
                }
                statuses.Add(new
                {
                    Horizon = horizon.Name,
                    Fold = fold.Id,
                    Status = model is null ? "TechnicalFallback" : "LightGbmMeta",
                    Reason = reason,
                    Rows = test.Length
                });
                await Save("status.json", statuses);
                Console.WriteLine($"{horizon.Name}/{fold.Id}: {test.Length} LightGBM comparison rows");
            }
        }
        await Save("observations.json", results);
        var summary = results.GroupBy(row => (row.Horizon, row.Cohort)).Select(group =>
        {
            ProbabilityMetrics Metrics(Func<LearnedFusionObservation, double[]> field)
            {
                var dates = group.GroupBy(row => row.DecisionAt).Select(date => ProbabilityMetrics.Compute(date.Select(field).ToArray(), date.Select(row => row.Class).ToArray())).ToArray();
                return new(group.Count(), dates.Average(row => row.LogLoss), dates.Average(row => row.Brier), dates.Average(row => row.Accuracy));
            }
            return new
            {
                group.Key.Horizon,
                group.Key.Cohort,
                Rows = group.Count(),
                Technical = Metrics(row => row.Technical),
                Fundamental = Metrics(row => row.Fundamental),
                Grid = Metrics(row => row.Grid),
                Learned = Metrics(row => row.Learned),
                PredictiveValidation = "NotEstablished"
            };
        }).ToArray();
        await Save("summary.json", summary);
        await Save("status.json", statuses);
    }
}
