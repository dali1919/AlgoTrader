using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using AlgoTrader.Ensemble.ML;
using AlgoTrader.Fundamental.ML;
using AlgoTrader.MachineLearning;
using AlgoTrader.Macro.ML;
using AlgoTrader.Technical.ML;

namespace AlgoTrader.Fundamental.Research;

public static class MetaAblationStudy
{
    public static async Task RunAsync(string baseStudy, string metaStudy, MetaAblationProtocol protocol, string output,
        CancellationToken cancellationToken = default)
    {
        protocol.Validate();
        if (Directory.Exists(output))
        {
            throw new IOException("A fresh ablation output directory is required.");
        }
        var json = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, WriteIndented = true };
        json.Converters.Add(new JsonStringEnumConverter());
        async Task<T> ReadAsync<T>(string path) => JsonSerializer.Deserialize<T>(await File.ReadAllTextAsync(path, cancellationToken), json)!;
        var baseBytes = await File.ReadAllBytesAsync(Path.Combine(baseStudy, "plan.json"), cancellationToken);
        using var basePlan = JsonDocument.Parse(baseBytes);
        var request = basePlan.RootElement.GetProperty("Request").Deserialize<FundamentalStudyRequest>(json)!;
        request.Validate();
        using var parent = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(metaStudy, "plan.json"), cancellationToken));
        var sourceBytes = await File.ReadAllBytesAsync(Path.Combine(baseStudy, "observations.json"), cancellationToken);
        if (request.Horizons.Length != 1 || parent.RootElement.GetProperty("BasePlanHash").GetString() != MlContentIdentity.Compute(baseBytes)
            || parent.RootElement.GetProperty("BaseObservationsHash").GetString() != MlContentIdentity.Compute(sourceBytes))
        {
            throw new InvalidDataException("The sealed parent source campaign and one target are required.");
        }
        var horizon = request.Horizons.Single();
        var sources = JsonSerializer.Deserialize<FundamentalStudyObservation[]>(sourceBytes, json)!
            .ToDictionary(row => (row.Symbol, row.DecisionAt, row.Fold));
        var observations = await ReadAsync<MacroMetaObservation[]>(Path.Combine(metaStudy, "observations.json"));
        var features = (await ReadAsync<MacroMlFeatures[]>(Path.Combine(metaStudy, "macro-feature-snapshots.json"))).ToDictionary(row => row.DecisionAt);
        var producers = new Dictionary<string, TechnicalTrendModel>();
        foreach (var directory in Directory.EnumerateDirectories(baseStudy))
        {
            foreach (var path in new[] { Path.Combine(directory, "technical.model.json"), Path.Combine(directory, "oof-technical.model.json") }.Where(File.Exists))
            {
                var model = await ReadAsync<TechnicalTrendModel>(path);
                if (model.Id != TechnicalTrendModel.ComputeId(model))
                {
                    throw new InvalidDataException("Intact technical producer artifacts are required for the historical reference.");
                }
                producers[model.Id] = model;
            }
        }
        Directory.CreateDirectory(output);
        async Task SaveAsync(string name, object value) => await File.WriteAllTextAsync(Path.Combine(output, name), JsonSerializer.Serialize(value, json), cancellationToken);
        await SaveAsync("plan.json", new
        {
            Version = "MetaComplementarity-v1",
            Protocol = protocol,
            request.DevelopmentSymbols,
            request.ExternalSymbols,
            BasePlanSha256 = Convert.ToHexString(SHA256.HashData(baseBytes)),
            SourceObservationsSha256 = Convert.ToHexString(SHA256.HashData(sourceBytes)),
            Parent = metaStudy,
            RegisteredAt = DateTimeOffset.UtcNow,
            Interpretation = "RetrospectiveExploratory;NoIndependentConfirmation;NoPromotion",
            Selection = "LastUniqueDateTail;InnerNativeFittingAndCalibrationStrictlyBeforeSelection;OuterRefitOnlyPastOof",
            Coverage = "IdenticalCompleteParentExpertPopulation;NoImputation;NewsExcluded"
        });
        var results = new List<MetaAblationObservation>();
        var maximumReplayError = 0.0;
        var replayRows = 0;
        foreach (var fold in request.Folds.Where(fold => !fold.IsOofHistoryOnly).OrderBy(fold => fold.TestStart))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var history = await ReadAsync<LightGbmMetaRow[]>(Path.Combine(metaStudy, fold.Id, "meta-inputs.json"));
            var original = await ReadAsync<LightGbmMetaModel>(Path.Combine(metaStudy, fold.Id, "three-expert.model.json"));
            if (original.OofDatasetHash != MlContentIdentity.Compute(history)
                || !original.DevelopmentSymbols.ToHashSet().SetEquals(request.DevelopmentSymbols))
            {
                throw new InvalidDataException("The exact sealed OOF input history is required.");
            }
            foreach (var row in history)
            {
                if (!request.DevelopmentSymbols.Contains(row.Input.Technical.Symbol) || row.LabelAvailableAt >= fold.TestStart
                    || row.LabelAvailableAt <= row.Input.Technical.DecisionAt || row.Input.Origin != "OutOfSample")
                {
                    throw new InvalidDataException("External, immature or in-sample inputs cannot enter selection.");
                }
                LightGbmMetaFeatures.CreateSnapshot(row.Input, original.Options, DateTimeOffset.UtcNow);
            }
            var dates = history.Select(row => row.Input.Technical.DecisionAt).Distinct().OrderBy(value => value).ToArray();
            var selectionStart = dates[(int)Math.Floor(dates.Length * (1 - protocol.SelectionFraction))];
            var inner = history.Where(row => row.Input.Technical.DecisionAt < selectionStart && row.LabelAvailableAt < selectionStart).ToArray();
            var selection = history.Where(row => row.Input.Technical.DecisionAt >= selectionStart).ToArray();
            var tests = observations.Where(row => row.Fold == fold.Id && row.Macro is not null).ToArray();
            var source = Path.Combine(baseStudy, horizon.Name + "-" + fold.Id);
            var technical = await ReadAsync<TechnicalTrendModel>(Path.Combine(source, "technical.model.json"));
            var fundamental = await ReadAsync<FundamentalModelArtifact>(Path.Combine(source, "fundamental.model.json"));
            if (fundamental.Id != FundamentalModelArtifact.ComputeId(fundamental))
            {
                throw new InvalidDataException("The intact parent fundamental producer artifact is required.");
            }
            var macroModel = await ReadAsync<MacroMlModel>(Path.Combine(metaStudy, "macro-" + fold.TestStart.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + ".model.json"));
            var macroPredictor = new MacroMlPredictor(macroModel);
            var testInputs = tests.Select(row =>
            {
                var actual = sources[(row.Symbol, row.DecisionAt, row.Fold)];
                if (actual.Class != row.Class || actual.TechnicalModelId != technical.Id || actual.FundamentalModelId != fundamental.Id
                    || !actual.Technical.SequenceEqual(row.Technical) || !actual.Fundamental.SequenceEqual(row.Fundamental))
                {
                    throw new InvalidDataException("Parent labels and expert forecasts must match the sealed source observations.");
                }
                var feature = features[row.DecisionAt] with
                {
                    Id = string.Empty,
                    Symbol = row.Symbol
                };
                feature = feature with
                {
                    Id = MacroMlFeatures.ComputeId(feature)
                };
                var macro = macroPredictor.Predict(feature);
                if (feature.Id != row.MacroFeatureId || macro.ModelId != row.MacroModelId || !macro.Probabilities.SequenceEqual(row.Macro!))
                {
                    throw new InvalidDataException("Native Macro replay differs from parent evidence.");
                }
                var signal = new MulticlassEngineSignal("Technical", technical.Id, row.Symbol, horizon.TargetId, horizon.HorizonSessions,
                    horizon.Currency, horizon.ClassNames.ToArray(), row.DecisionAt, technical.CalibrationKnowledgeThrough, row.Technical);
                return new LightGbmMetaRow(new(signal, signal with
                {
                    Engine = "Fundamental",
                    ModelId = fundamental.Id,
                    KnowledgeThrough = fundamental.CalibrationKnowledgeThrough,
                    Probabilities = row.Fundamental
                }, "Equity", [], "OutOfSample",
                    Macro: macro, MacroKnowledgeMode: macroModel.Options.KnowledgeMode), actual.LabelAvailableAt, row.Class);
            }).ToArray();
            double[][] Predict(LightGbmMetaModel model, LightGbmMetaRow[] rows)
                => new LightGbmMetaPredictor(model).PredictMany(rows.Select(row => LightGbmMetaFeatures.CreateSnapshot(row.Input,
                    model.Options, DateTimeOffset.UtcNow)).ToArray()).Select(row => row.Probabilities).ToArray();
            var oldThree = Predict(original, testInputs);
            var oldTwo = Predict(await ReadAsync<LightGbmMetaModel>(Path.Combine(metaStudy, fold.Id, "two-expert.model.json")),
                testInputs.Select(row => row with { Input = row.Input with { Macro = null, MacroKnowledgeMode = null } }).ToArray());
            for (var index = 0; index < tests.Length; index++)
            {
                maximumReplayError = Math.Max(maximumReplayError, oldThree[index].Zip(tests[index].TechnicalFundamentalMacro!, (a, b) => Math.Abs(a - b)).Max());
                maximumReplayError = Math.Max(maximumReplayError, oldTwo[index].Zip(tests[index].TechnicalFundamental, (a, b) => Math.Abs(a - b)).Max());
            }
            if (maximumReplayError > 1e-12)
            {
                throw new InvalidDataException("Native parent meta-model replay differs from archived forecasts.");
            }
            replayRows += tests.Length;
            Directory.CreateDirectory(Path.Combine(output, fold.Id));
            await SaveAsync(Path.Combine(fold.Id, "oof-inputs.json"), history);
            await SaveAsync(Path.Combine(fold.Id, "test-inputs.json"), testInputs);
            var validation = new Dictionary<string, ProbabilityMetrics>();
            var forecasts = new Dictionary<string, double[][]>();
            var innerReferences = References(inner, selection, original.Options, producers, protocol.BlendAlphas);
            var outerReferences = References(history, testInputs, original.Options, producers, protocol.BlendAlphas);
            foreach (var reference in innerReferences)
            {
                validation.Add(reference.Key, Metrics(reference.Value, selection));
                forecasts.Add(reference.Key, outerReferences[reference.Key]);
            }
            foreach (var candidate in protocol.Candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (candidate.Options.PartitionOptions != original.Options.PartitionOptions || candidate.Options.MacroTarget is null
                    || candidate.Options.ContextFeatures.Length != 0 || candidate.Options.CategoryFeatures.Length != 0 || candidate.Options.OutputTarget is not null)
                {
                    throw new ArgumentException("Ablations preserve the parent target, chronological partition and source context.");
                }
                var innerModel = new LightGbmMetaTrainer().Train(inner, candidate.Options, selectionStart, request.DevelopmentSymbols);
                await SaveAsync(Path.Combine(fold.Id, candidate.Name + ".inner.model.json"), innerModel);
                validation.Add(candidate.Name, Metrics(Predict(innerModel, selection), selection));
                var outerModel = new LightGbmMetaTrainer().Train(history, candidate.Options, fold.TestStart, request.DevelopmentSymbols);
                var modelFile = Path.Combine(fold.Id, candidate.Name + ".model.json");
                await SaveAsync(modelFile, outerModel);
                forecasts.Add(candidate.Name, Predict(await ReadAsync<LightGbmMetaModel>(Path.Combine(output, modelFile)), testInputs));
            }
            var winner = validation.OrderBy(item => item.Value.LogLoss).ThenBy(item => item.Value.Brier).ThenBy(item => item.Key, StringComparer.Ordinal).First().Key;
            forecasts.Add("OriginalTF", oldTwo);
            forecasts.Add("OriginalTFM", oldThree);
            await SaveAsync(Path.Combine(fold.Id, "selection.json"), new
            {
                Winner = winner,
                SelectionStart = selectionStart,
                OuterStart = fold.TestStart,
                InnerRows = inner.Length,
                SelectionRows = selection.Length,
                InnerKnowledgeThrough = inner.Max(row => row.LabelAvailableAt),
                SelectionKnowledgeThrough = selection.Max(row => row.LabelAvailableAt),
                Validation = validation,
                OofHash = MlContentIdentity.Compute(history),
                PredictiveValidation = "NotEstablished"
            });
            for (var index = 0; index < tests.Length; index++)
            {
                var row = tests[index];
                var values = forecasts.ToDictionary(item => item.Key, item => item.Value[index]);
                values.Add("Selected", values[winner]);
                values.Add("Technical", row.Technical);
                values.Add("Fundamental", row.Fundamental);
                values.Add("Macro", row.Macro!);
                results.Add(new(row.Symbol, row.DecisionAt, fold.Id, row.Cohort, row.Class, winner, values));
            }
            await SaveAsync("observations.json", results);
            Console.WriteLine($"{fold.Id}: selected {winner}, {tests.Length} complete observations");
        }
        await SaveAsync("summary.json", results.GroupBy(row => row.Cohort).ToDictionary(group => group.Key,
            group => group.First().Forecasts.Keys.ToDictionary(name => name,
                name => Metrics(group.Select(row => row.Forecasts[name]).ToArray(), group.Select(row => row.DecisionAt).ToArray(), group.Select(row => row.Class).ToArray()))));
        await SaveAsync("replay-verification.json", new
        {
            CheckedRows = replayRows,
            MaximumProbabilityError = maximumReplayError,
            Status = "VerifiedNativeParentMetaAndMacroReplay",
            ProducerEvidence = "SealedPriorSourceCampaign;NotReingestedOrRetrained",
            Promotion = "NotRequested"
        });
    }

    private static ProbabilityMetrics Metrics(double[][] probabilities, LightGbmMetaRow[] rows)
    {
        return Metrics(probabilities, rows.Select(row => row.Input.Technical.DecisionAt).ToArray(), rows.Select(row => row.Class).ToArray());
    }

    private static ProbabilityMetrics Metrics(double[][] probabilities, DateTimeOffset[] dates, int[] labels)
    {
        var perDate = Enumerable.Range(0, dates.Length).GroupBy(index => dates[index])
            .Select(group => ProbabilityMetrics.Compute(group.Select(index => probabilities[index]).ToArray(), group.Select(index => labels[index]).ToArray())).ToArray();
        return new(dates.Length, perDate.Average(value => value.LogLoss), perDate.Average(value => value.Brier), perDate.Average(value => value.Accuracy));
    }

    private static Dictionary<string, double[][]> References(LightGbmMetaRow[] history, LightGbmMetaRow[] rows, LightGbmMetaOptions options,
        Dictionary<string, TechnicalTrendModel> producers, double[] alphas)
    {
        var dates = history.Select(row => row.Input.Technical.DecisionAt).Distinct().OrderBy(value => value).ToArray();
        var boundary = dates[(int)Math.Floor(dates.Length * (1 - options.PartitionOptions.CalibrationFraction))];
        var fitting = history.Where(row => row.Input.Technical.DecisionAt < boundary && row.LabelAvailableAt < boundary).ToArray();
        var counts = fitting.GroupBy(row => row.Input.Technical.DecisionAt).ToDictionary(group => group.Key, group => group.Count());
        var classes = rows[0].Input.Technical.ClassOrder.Length;
        var mass = Enumerable.Range(0, classes).Select(label => 1.0 + fitting.Where(row => row.Class == label).Sum(row => 1.0 / counts[row.Input.Technical.DecisionAt])).ToArray();
        var prior = mass.Select(value => value / mass.Sum()).ToArray();
        var result = new Dictionary<string, double[][]>
        {
            ["Uniform"] = rows.Select(_ => Enumerable.Repeat(1.0 / classes, classes).ToArray()).ToArray(),
            ["FittingPrior"] = rows.Select(_ => prior.ToArray()).ToArray(),
            ["NativeTrainingPrior"] = rows.Select(row =>
            {
                var model = producers[row.Input.Technical.ModelId];
                return (model.AssetTrainingFrequencies.GetValueOrDefault(row.Input.Technical.Symbol) ?? model.TrainingFrequencies).ToArray();
            }).ToArray()
        };
        for (var mask = 1; mask < 8; mask++)
        {
            var indices = Enumerable.Range(0, 3).Where(index => (mask & (1 << index)) != 0).ToArray();
            var name = string.Concat(indices.Select(index => new[] { "T", "F", "M" }[index]));
            foreach (var alpha in alphas)
            {
                result.Add("Pool-" + name + "-" + alpha.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), rows.Select(row =>
                {
                    var source = new[] { row.Input.Technical.Probabilities, row.Input.Fundamental!.Probabilities, row.Input.Macro!.Probabilities };
                    return Enumerable.Range(0, classes).Select(label => alpha * indices.Average(index => source[index][label]) + (1 - alpha) * prior[label]).ToArray();
                }).ToArray());
            }
        }
        return result;
    }
}
