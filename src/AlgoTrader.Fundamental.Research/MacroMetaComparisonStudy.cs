using System.Text.Json.Serialization;
using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.Ensemble.ML;
using AlgoTrader.Fundamental.Features;
using AlgoTrader.Fundamental.ML;
using AlgoTrader.MachineLearning;
using AlgoTrader.Macro.ML;
using AlgoTrader.Technical.ML;

namespace AlgoTrader.Fundamental.Research;

public static class MacroMetaComparisonStudy
{
    public static async Task RunAsync(string baseStudy, NativeMacroVintage[] vintages, MacroMlOptions macroOptions,
        LightGbmMetaOptions metaOptions, Dictionary<string, string> assets, string output, CancellationToken cancellationToken = default)
    {
        macroOptions.Validate();
        metaOptions.Validate();
        if (Directory.Exists(output) || metaOptions.MacroTarget is not null || metaOptions.ContextFeatures.Length != 0 || metaOptions.CategoryFeatures.Length != 0)
        {
            throw new ArgumentException("A fresh output directory and frozen two-expert baseline without extra context are required.");
        }
        var json = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, WriteIndented = true };
        json.Converters.Add(new JsonStringEnumConverter());
        var planBytes = await File.ReadAllBytesAsync(Path.Combine(baseStudy, "plan.json"), cancellationToken);
        using var document = JsonDocument.Parse(planBytes);
        var request = document.RootElement.GetProperty("Request").Deserialize<FundamentalStudyRequest>(json)!;
        request.Validate();
        if (request.Profile is not ("Corporate" or CorporateFeatureProfiles.Eight) || request.Horizons.Length != 1
            || request.DevelopmentSymbols.Concat(request.ExternalSymbols).Any(symbol => !assets.TryGetValue(symbol, out var asset) || asset != "Equity"))
        {
            throw new ArgumentException("This controlled US macro experiment requires one corporate equity target and explicit asset classes.");
        }
        var horizon = request.Horizons.Single();
        if (macroOptions.TargetId != horizon.TargetId || macroOptions.HorizonSessions != horizon.HorizonSessions
            || macroOptions.Currency != horizon.Currency || !macroOptions.ClassOrder.SequenceEqual(horizon.ClassNames))
        {
            throw new ArgumentException("Macro labels must match the actual retained price-return target.");
        }
        // Regenerate native base predictions before accepting any retained OOF probabilities.
        Console.WriteLine("Verifying retained native Technical/Fundamental predictions...");
        await FundamentalStudyReplay.VerifyAsync(baseStudy, request.PriceSeriesPath, cancellationToken);
        var seriesBytes = await File.ReadAllBytesAsync(request.PriceSeriesPath, cancellationToken);
        var series = JsonSerializer.Deserialize<TechnicalMlSeries[]>(seriesBytes, json)!;
        var featureBytes = await File.ReadAllBytesAsync(Path.Combine(baseStudy, "feature-snapshots.json"), cancellationToken);
        var corporateFeatures = JsonSerializer.Deserialize<FundamentalFeatureSnapshot[]>(featureBytes, json)!.ToDictionary(row => (row.Symbol, row.DecisionAt));
        var observationBytes = await File.ReadAllBytesAsync(Path.Combine(baseStudy, "observations.json"), cancellationToken);
        var observations = JsonSerializer.Deserialize<FundamentalStudyObservation[]>(observationBytes, json)!;
        var market = series.Where(row => request.DevelopmentSymbols.Contains(row.Symbol)).SelectMany(row => TechnicalMlDataset.Build(row, horizon.ReturnProtocol))
            .Where(row => !request.ObservationStart.HasValue || row.AsOf >= request.ObservationStart.Value)
            .ToDictionary(row => (row.Symbol, row.AsOf));
        Console.WriteLine("Building vintage-aware macro feature snapshots...");
        var builder = new MacroMlFeatureBuilder(vintages);
        var dates = new Dictionary<DateTimeOffset, MacroMlFeatures>();
        MacroMlFeatures Features(string symbol, DateTimeOffset decision)
        {
            if (!dates.TryGetValue(decision, out var template))
            {
                template = builder.Build("US-MACRO", decision, macroOptions);
                dates.Add(decision, template);
            }
            var value = template with
            {
                Id = string.Empty,
                Symbol = symbol
            };
            return value with
            {
                Id = MacroMlFeatures.ComputeId(value)
            };
        }
        var training = market.Values.Where(row => row.LabelEndAt.HasValue && row.ForwardReturn.HasValue)
            .Select(row => new MacroMlTrainingRow(Features(row.Symbol, row.AsOf), row.LabelEndAt!.Value, horizon.Classify(row.ForwardReturn!.Value)))
            .Where(row => row.Features.Values.Where((_, i) => i % 2 == 1).All(value => value == 1)).ToArray();
        Directory.CreateDirectory(output);
        async Task SaveAsync(string name, object value) => await File.WriteAllTextAsync(Path.Combine(output, name), JsonSerializer.Serialize(value, json), cancellationToken);
        await SaveAsync("plan.json", new
        {
            Version = "MacroThreeExpertComparison-v1",
            MacroOptions = macroOptions,
            MetaOptions = metaOptions,
            BasePlanHash = MlContentIdentity.Compute(planBytes),
            MarketHash = MlContentIdentity.Compute(seriesBytes),
            CorporateFeaturesHash = MlContentIdentity.Compute(featureBytes),
            BaseObservationsHash = MlContentIdentity.Compute(observationBytes),
            MacroSourcesHash = MlContentIdentity.Compute(vintages),
            DevelopmentSymbols = request.DevelopmentSymbols,
            ExternalSymbols = request.ExternalSymbols,
            MacroRefitSchedule = "JanuaryAndJuly;trainingAndCalibrationLabelsStrictlyBeforeAnchor",
            RegisteredAt = DateTimeOffset.UtcNow,
            PredictiveValidation = "NotEstablished",
            PortfolioProfitability = "NotEvaluated",
            TemporalQualification = macroOptions.KnowledgeMode,
            Population = "PairedCorporateCoverageOnly"
        });
        await SaveAsync("macro-vintages.json", vintages);
        var models = new Dictionary<DateTimeOffset, (MacroMlModel Model, MacroMlPredictor Predictor)>();
        async Task<(MacroMlModel Model, MacroMlPredictor Predictor)> ModelAtAsync(DateTimeOffset anchor)
        {
            if (!models.TryGetValue(anchor, out var result))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var model = new MacroMlTrainer().Train(training.Where(row => row.LabelAvailableAt < anchor).ToArray(), macroOptions, anchor, request.DevelopmentSymbols);
                var name = "macro-" + anchor.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + ".model.json";
                await SaveAsync(name, model);
                model = JsonSerializer.Deserialize<MacroMlModel>(await File.ReadAllTextAsync(Path.Combine(output, name), cancellationToken), json)!;
                result = (model, new MacroMlPredictor(model));
                models.Add(anchor, result);
                Console.WriteLine($"Macro frozen at {anchor:yyyy-MM-dd}: {model.TrainingClassCounts.Sum()} fitting rows");
            }
            return result;
        }
        async Task<MulticlassEngineSignal?> MacroAtAsync(string symbol, DateTimeOffset decision)
        {
            var features = Features(symbol, decision);
            if (features.Values.Where((_, i) => i % 2 == 1).Any(value => value != 1))
            {
                return null;
            }
            var anchor = new DateTimeOffset(decision.Year, decision.Month <= 6 ? 1 : 7, 1, 0, 0, 0, TimeSpan.Zero);
            return (await ModelAtAsync(anchor)).Predictor.Predict(Features(symbol, decision));
        }
        var history = Array.Empty<EnsembleValidationRow>();
        var results = new List<MacroMetaObservation>();
        var threeOptions = metaOptions with
        {
            MacroTarget = new(horizon.TargetId, horizon.HorizonSessions, horizon.Currency, horizon.ClassNames.ToArray()),
            MacroKnowledgeMode = macroOptions.KnowledgeMode
        };
        foreach (var fold in request.Folds.OrderBy(value => value.TestStart))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var tests = observations.Where(row => row.Fold == fold.Id && row.Horizon == horizon.Name).ToArray();
            if (tests.Length == 0)
            {
                continue;
            }
            var source = Path.Combine(baseStudy, horizon.Name + "-" + fold.Id);
            var technical = JsonSerializer.Deserialize<TechnicalTrendModel>(await File.ReadAllTextAsync(Path.Combine(source, "technical.model.json"), cancellationToken), json)!;
            var fundamental = JsonSerializer.Deserialize<FundamentalModelArtifact>(await File.ReadAllTextAsync(Path.Combine(source, "fundamental.model.json"), cancellationToken), json)!;
            var oof = JsonSerializer.Deserialize<EnsembleValidationRow[]>(await File.ReadAllTextAsync(Path.Combine(source, "weight-selection.json"), cancellationToken), json)!;
            await LearnedFusionStudy.VerifyRetainedOofAsync(source, oof, market, corporateFeatures, request.DevelopmentSymbols, fold.TestStart, cancellationToken);
            history = LearnedOofHistory.Merge(history, oof, fold.TestStart, request.DevelopmentSymbols);
            if (fold.IsOofHistoryOnly)
            {
                continue;
            }
            var rows = new List<LightGbmMetaRow>();
            foreach (var row in history)
            {
                var macro = await MacroAtAsync(row.Technical.Symbol, row.Technical.DecisionAt);
                if (macro is null)
                {
                    continue;
                }
                var input = new LightGbmMetaInput(row.Technical, row.Fundamental, assets[row.Technical.Symbol], [], "OutOfSample",
                    Macro: macro, MacroKnowledgeMode: macroOptions.KnowledgeMode);
                rows.Add(new(input, row.LabelAvailableAt, row.Class));
            }
            var directory = fold.Id;
            Directory.CreateDirectory(Path.Combine(output, directory));
            await SaveAsync(Path.Combine(directory, "meta-inputs.json"), rows);
            await SaveAsync(Path.Combine(directory, "coverage.json"), new
            {
                EligibleOofRows = history.Length,
                CoveredOofRows = rows.Count,
                ExcludedOofRows = history.Length - rows.Count
            });
            var two = new LightGbmMetaTrainer().Train(rows.Select(row => row with { Input = row.Input with { Macro = null, MacroKnowledgeMode = null } }).ToArray(), metaOptions, fold.TestStart, request.DevelopmentSymbols);
            var three = new LightGbmMetaTrainer().Train(rows.ToArray(), threeOptions, fold.TestStart, request.DevelopmentSymbols);
            await SaveAsync(Path.Combine(directory, "two-expert.model.json"), two);
            await SaveAsync(Path.Combine(directory, "three-expert.model.json"), three);
            two = JsonSerializer.Deserialize<LightGbmMetaModel>(await File.ReadAllTextAsync(Path.Combine(output, directory, "two-expert.model.json"), cancellationToken), json)!;
            three = JsonSerializer.Deserialize<LightGbmMetaModel>(await File.ReadAllTextAsync(Path.Combine(output, directory, "three-expert.model.json"), cancellationToken), json)!;
            var twoPredictor = new LightGbmMetaPredictor(two);
            var threePredictor = new LightGbmMetaPredictor(three);
            // Freeze this outer fold's macro model once; do not refit on outer-test labels.
            var macroModel = await ModelAtAsync(fold.TestStart);
            foreach (var row in tests)
            {
                var technicalSignal = new MulticlassEngineSignal("Technical", row.TechnicalModelId, row.Symbol, row.TargetId, horizon.HorizonSessions,
                    horizon.Currency, horizon.ClassNames.ToArray(), row.DecisionAt, technical.CalibrationKnowledgeThrough, row.Technical);
                var fundamentalSignal = technicalSignal with
                {
                    Engine = "Fundamental",
                    ModelId = row.FundamentalModelId,
                    KnowledgeThrough = fundamental.CalibrationKnowledgeThrough,
                    Probabilities = row.Fundamental
                };
                var macroFeatures = Features(row.Symbol, row.DecisionAt);
                var complete = macroFeatures.Values.Where((_, i) => i % 2 == 1).All(value => value == 1);
                var macroSignal = complete ? macroModel.Predictor.Predict(macroFeatures) : null;
                var input = new LightGbmMetaInput(technicalSignal, fundamentalSignal, assets[row.Symbol], [], "OutOfSample");
                var twoPrediction = twoPredictor.Predict(LightGbmMetaFeatures.CreateSnapshot(input, metaOptions, DateTimeOffset.UtcNow));
                var threePrediction = macroSignal is null ? null : threePredictor.Predict(LightGbmMetaFeatures.CreateSnapshot(input with
                {
                    Macro = macroSignal,
                    MacroKnowledgeMode = macroOptions.KnowledgeMode
                }, threeOptions, DateTimeOffset.UtcNow));
                results.Add(new(row.Symbol, row.DecisionAt, fold.Id, row.Cohort, row.Class, row.Technical, row.Fundamental, macroSignal?.Probabilities,
                    twoPrediction.Probabilities, threePrediction?.Probabilities, macroSignal?.ModelId, two.Id, three.Id, macroFeatures.Id,
                    macroSignal is null ? "MissingOrStaleMacroFeatures" : null));
            }
            await SaveAsync("observations.json", results);
            Console.WriteLine($"{fold.Id}: {tests.Length} paired T/F/M observations");
        }
        await SaveAsync("macro-feature-snapshots.json", dates.Values.OrderBy(row => row.DecisionAt).ToArray());
        var summary = results.GroupBy(row => row.Cohort).Select(group =>
        {
            var covered = group.Where(row => row.TechnicalFundamentalMacro is not null).ToArray();
            ProbabilityMetrics Metrics(Func<MacroMetaObservation, double[]> selector)
            {
                var perDate = covered.GroupBy(row => row.DecisionAt).Select(date => ProbabilityMetrics.Compute(date.Select(selector).ToArray(), date.Select(row => row.Class).ToArray())).ToArray();
                if (perDate.Length == 0)
                {
                    throw new InvalidOperationException("No paired macro coverage exists for this cohort.");
                }
                return new(covered.Length, perDate.Average(row => row.LogLoss), perDate.Average(row => row.Brier), perDate.Average(row => row.Accuracy));
            }
            return new
            {
                Cohort = group.Key,
                TotalRows = group.Count(),
                CoveredRows = covered.Length,
                UnavailableRows = group.Count() - covered.Length,
                Technical = Metrics(row => row.Technical),
                Fundamental = Metrics(row => row.Fundamental),
                Macro = Metrics(row => row.Macro!),
                TwoExperts = Metrics(row => row.TechnicalFundamental),
                ThreeExperts = Metrics(row => row.TechnicalFundamentalMacro!),
                PredictiveValidation = "NotEstablished",
                ComparisonPopulation = "IdenticalCoveredDatesAndAssets"
            };
        }).ToArray();
        await SaveAsync("summary.json", summary);
    }
}
