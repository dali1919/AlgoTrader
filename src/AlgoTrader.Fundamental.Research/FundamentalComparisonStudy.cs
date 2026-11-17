using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using AlgoTrader.Ensemble.ML;
using AlgoTrader.Fundamental.Features;
using AlgoTrader.Fundamental.ML;
using AlgoTrader.Fundamental.Sources;
using AlgoTrader.MachineLearning;
using AlgoTrader.Technical.ML;

namespace AlgoTrader.Fundamental.Research;

public static class FundamentalComparisonStudy
{
    private static readonly JsonSerializerOptions Json = CreateJson();

    public static async Task RunAsync(FundamentalStudyRequest request, string output, CancellationToken cancellationToken = default,
        Func<string, IMlResearchStore>? storeFactory = null)
    {
        request.Validate();
        if (Directory.Exists(output))
        {
            throw new IOException("A new output directory is required; existing evidence cannot be overwritten.");
        }
        var marketBytes = await File.ReadAllBytesAsync(request.PriceSeriesPath, cancellationToken);
        var manifestPath = Path.Combine(request.SourceDirectory, "manifest.json");
        var manifestBytes = await File.ReadAllBytesAsync(manifestPath, cancellationToken);
        Directory.CreateDirectory(output);
        await SaveAsync(Path.Combine(output, "plan.json"), new
        {
            Version = "fundamental-comparison-v2",
            Request = request,
            MarketHash = Convert.ToHexString(SHA256.HashData(marketBytes)),
            SourceManifestHash = Convert.ToHexString(SHA256.HashData(manifestBytes)),
            RegisteredAt = DateTimeOffset.UtcNow,
            PredictiveValidation = "NotEstablished",
            ProbabilityComparison = "MatchedPurgedProtocolNotDirectlyComparableToOlderCampaignScores",
            TechnicalTrainingHistory = "AllAvailableRegardlessOfFundamentalWindowWinner",
            MacroAvailability = "MonthlyVintageSnapshotsConservativeNextSourceDay;NotExactReleaseTimestamp",
            EconomicSimulation = "NotImplementedInThisCampaign"
        }, cancellationToken);
        var symbols = request.DevelopmentSymbols.Concat(request.ExternalSymbols).ToHashSet(StringComparer.Ordinal);
        var series = JsonSerializer.Deserialize<TechnicalMlSeries[]>(marketBytes, Json)
            ?? throw new InvalidDataException("Qualified market series are required.");
        series = series.Where(item => symbols.Contains(item.Symbol)).Select(item => item with
        {
            Bars = item.Bars.Where(bar => bar.AvailableAt <= request.EvaluationCutoff).ToArray()
        }).ToArray();
        if (series.Length != symbols.Count || series.Select(item => item.Symbol).Distinct().Count() != symbols.Count)
        {
            throw new ArgumentException("Every declared instrument requires exactly one qualified price series.");
        }
        var facts = await LoadFactsAsync(request, manifestBytes, cancellationToken);
        await SaveAsync(Path.Combine(output, "source-facts.json"), facts, cancellationToken);
        var snapshots = BuildSnapshots(request, series, facts);
        await SaveAsync(Path.Combine(output, "feature-snapshots.json"), snapshots.Values.ToArray(), cancellationToken);
        var datasets = new Dictionary<string, TechnicalMlRow[]>();
        var verifiedLabels = new Dictionary<string, int>();
        foreach (var horizon in request.Horizons)
        {
            var rows = series.SelectMany(item => TechnicalMlDataset.Build(item, horizon.ReturnProtocol))
                .Where(row => (!request.ObservationStart.HasValue || row.AsOf >= request.ObservationStart.Value)
                    && row.LabelEndAt <= request.EvaluationCutoff && row.ForwardReturn.HasValue)
                .OrderBy(row => row.AsOf).ThenBy(row => row.Symbol, StringComparer.Ordinal).ToArray();
            var verified = series.Sum(item => StudyDataCertificate.VerifyLabels(item, horizon,
                rows.Where(row => row.Symbol == item.Symbol).ToArray(), request.ObservationStart, request.EvaluationCutoff));
            datasets.Add(horizon.TargetId, rows);
            verifiedLabels.Add(horizon.TargetId, verified);
        }
        foreach (var snapshot in snapshots.Values)
        {
            snapshot.Validate();
        }
        await SaveAsync(Path.Combine(output, "data-certificate.json"), new StudyDataCertificate(
            "PassedScopedResearchChecks", Convert.ToHexString(SHA256.HashData(marketBytes)),
            Convert.ToHexString(SHA256.HashData(manifestBytes)), request.KnowledgeMode.ToString(), series.Length,
            snapshots.Count, verifiedLabels,
            ["Single price vendor; no independent cross-vendor reconciliation",
             "Historical reconstruction is not proof of historically observed ingestion",
             "Split-adjusted prices exclude dividends; current universe has survivorship selection",
             "Previously inspected test periods are reused; predictive and economic validity are not certified"]), cancellationToken);
        var observations = new List<FundamentalStudyObservation>();
        var statuses = new List<object>();
        foreach (var horizon in request.Horizons)
        {
            if (horizon.TargetKind != "AbsoluteNetReturn")
            {
                throw new ArgumentException("This study requires the declared absolute-return baseline; relative targets need an explicit benchmark dataset.");
            }
            var all = datasets[horizon.TargetId];
            var covered = all.Where(row => snapshots.TryGetValue((row.Symbol, row.AsOf), out var snapshot)
                && (request.Profile != "Corporate" || request.FundamentalFeatures is not null && !request.FundamentalFeatures.Contains("DebtToAssets")
                    || snapshot.HasQualifiedDebt())
                && snapshot.Values.Count(value => value.HasValue) >= snapshot.Values.Length * (request.Profile is "Macro" or CorporateFeatureProfiles.Eight ? 1 : request.MinimumFeatureCoverage)).ToArray();
            var development = covered.Where(row => request.DevelopmentSymbols.Contains(row.Symbol)).ToArray();
            var technicalDevelopment = all.Where(row => request.DevelopmentSymbols.Contains(row.Symbol)).ToArray();
            foreach (var declaredFold in request.Folds.OrderBy(item => item.TestStart))
            {
                var fold = request.ProducerCalibrationMonths.HasValue
                    ? declaredFold with
                    {
                        CalibrationStart = declaredFold.WeightSelectionStart.AddMonths(-request.ProducerCalibrationMonths.Value)
                    }
                    : declaredFold;
                cancellationToken.ThrowIfCancellationRequested();
                var directory = Path.Combine(output, horizon.Name + "-" + fold.Id);
                Directory.CreateDirectory(directory);
                try
                {
                    var policy = new FundamentalTrainingOptions(horizon.TargetId, horizon.HorizonSessions, horizon.Currency,
                        horizon.ClassNames.ToArray(), MinimumClassSupport: request.MinimumClassSupport,
                        MinimumCalibrationRows: request.MinimumCalibrationRows, MinimumCalibrationDates: request.MinimumCalibrationDates,
                        Seed: horizon.Seed, MinimumCoverage: request.Profile is "Macro" or CorporateFeatureProfiles.Eight ? 1 : request.MinimumFeatureCoverage);
                    FundamentalTrainingRow FundamentalRow(TechnicalMlRow row) => new(snapshots[(row.Symbol, row.AsOf)],
                        row.LabelEndAt!.Value, horizon.Classify(row.ForwardReturn!.Value));
                    var selection = development.Where(row => row.AsOf >= fold.WeightSelectionStart && row.LabelEndAt < fold.TestStart).ToArray();
                    var test = covered.Where(row => row.AsOf >= fold.TestStart && row.AsOf < fold.TestEnd).ToArray();
                    async Task<(TechnicalTrendModel Technical, FundamentalModelArtifact Fundamental)> FitAsync(
                        DateTimeOffset calibrationStart, DateTimeOffset fitThrough, string prefix)
                    {
                        var innerStart = calibrationStart.AddYears(-request.InnerValidationYears);
                        var innerValidation = development.Where(row => row.AsOf >= innerStart && row.LabelEndAt < calibrationStart).ToArray();
                        var grid = new List<FundamentalGridCandidate>();
                        foreach (var history in request.HistoryYears ?? [5, 0])
                        {
                            foreach (var l2 in request.L2Grid ?? [0.01, 0.1, 1])
                            {
                                try
                                {
                                    var innerTraining = development.Where(row => row.LabelEndAt < innerStart
                                        && (history == 0 || row.AsOf >= innerStart.AddYears(-history))).ToArray();
                                    var candidate = new FundamentalTrainer().Train(innerTraining.Select(FundamentalRow).ToArray(),
                                        innerValidation.Select(FundamentalRow).ToArray(), policy with
                                        {
                                            L2 = l2
                                        }, innerStart, calibrationStart);
                                    // Coefficients never see this validation. Evaluate RAW outputs: its fitted temperature cannot select itself.
                                    var scored = ScoreRawValidation(candidate, innerValidation.Select(FundamentalRow).ToArray());
                                    grid.Add(new(l2, history, "Completed", ProbabilityMetrics.Compute(scored,
                                        innerValidation.Select(row => horizon.Classify(row.ForwardReturn!.Value)).ToArray()), null));
                                }
                                catch (ArgumentException exception)
                                {
                                    grid.Add(new(l2, history, "InsufficientSupport", null, exception.Message));
                                }
                            }
                        }
                        await SaveAsync(Path.Combine(directory, prefix + "grid.json"), grid, cancellationToken);
                        var winner = grid.Where(item => item.Metrics is not null).OrderBy(item => item.Metrics!.LogLoss)
                            .ThenBy(item => item.Metrics!.Brier).ThenBy(item => item.HistoryYears).ThenBy(item => item.L2).FirstOrDefault();
                        if (winner is null)
                        {
                            throw new ArgumentException("No frozen fundamental candidate has sufficient purged inner support.");
                        }
                        var training = development.Where(row => row.LabelEndAt < calibrationStart
                            && (winner.HistoryYears == 0 || row.AsOf >= calibrationStart.AddYears(-winner.HistoryYears))).ToArray();
                        var calibration = development.Where(row => row.AsOf >= calibrationStart && row.LabelEndAt < fitThrough).ToArray();
                        var technicalTraining = technicalDevelopment.Where(row => row.LabelEndAt < calibrationStart).ToArray();
                        var technicalCalibration = technicalDevelopment.Where(row => row.AsOf >= calibrationStart && row.LabelEndAt < fitThrough).ToArray();
                        await SaveAsync(Path.Combine(directory, prefix + "support.json"), new
                        {
                            TechnicalPartition = StudyPartitionCertificate.Create(technicalTraining, technicalCalibration, request.DevelopmentSymbols, calibrationStart, fitThrough),
                            FundamentalPartition = StudyPartitionCertificate.Create(training, calibration, request.DevelopmentSymbols, calibrationStart, fitThrough),
                            CalibrationStart = calibrationStart,
                            FitThrough = fitThrough,
                            PartitionRule = "DevelopmentOnly;TrainingLabelBeforeCalibration;CalibrationLabelBeforeFit;OuterTestExcluded",
                            TechnicalTraining = Support(technicalTraining, horizon),
                            TechnicalCalibration = Support(technicalCalibration, horizon),
                            Training = Support(training, horizon),
                            Calibration = Support(calibration, horizon),
                            WeightSelection = Support(selection, horizon),
                            Test = Support(test, horizon),
                            EligibleTestRows = all.Count(row => row.AsOf >= fold.TestStart && row.AsOf < fold.TestEnd),
                            CoveredTestRows = test.Length,
                            ChosenL2 = winner.L2,
                            winner.HistoryYears
                        }, cancellationToken);
                        var fundamental = new FundamentalTrainer().Train(training.Select(FundamentalRow).ToArray(),
                            calibration.Select(FundamentalRow).ToArray(), policy with
                            {
                                L2 = winner.L2
                            }, calibrationStart, fitThrough);
                        // Freeze the technical control independently of the fundamental history search.
                        var technical = new TechnicalTrendTrainer().Train(new(technicalTraining, technicalCalibration, [], calibrationStart, fitThrough),
                            horizon, TechnicalMlAlgorithm.LogisticRegression, request.DatasetVersion);
                        await SaveAsync(Path.Combine(directory, prefix + "fundamental.model.json"), fundamental, cancellationToken);
                        await SaveAsync(Path.Combine(directory, prefix + "technical.model.json"), technical, cancellationToken);
                        fundamental = JsonSerializer.Deserialize<FundamentalModelArtifact>(await File.ReadAllTextAsync(Path.Combine(directory, prefix + "fundamental.model.json"), cancellationToken), Json)!;
                        technical = JsonSerializer.Deserialize<TechnicalTrendModel>(await File.ReadAllTextAsync(Path.Combine(directory, prefix + "technical.model.json"), cancellationToken), Json)!;
                        return (technical, fundamental);
                    }
                    var prefix = request.ProducerCalibrationMonths.HasValue ? "oof-" : string.Empty;
                    var (technical, fundamental) = await FitAsync(fold.CalibrationStart, fold.WeightSelectionStart, prefix);
                    MulticlassEngineSignal TechnicalSignal(TechnicalMlRow row, double[] probabilities) => new("Technical", technical.Id,
                        row.Symbol, horizon.TargetId, horizon.HorizonSessions, horizon.Currency, horizon.ClassNames.ToArray(), row.AsOf,
                        technical.CalibrationKnowledgeThrough, probabilities);
                    var technicalSelection = new TechnicalTrendPredictor().PredictVariants(technical, selection);
                    var fundamentalSelection = new FundamentalPredictor().PredictMany(fundamental, selection.Select(row => snapshots[(row.Symbol, row.AsOf)]).ToArray());
                    var selectionRows = selection.Select((row, index) => new EnsembleValidationRow(TechnicalSignal(row, technicalSelection[index].Selected),
                        fundamentalSelection[index].Signal, row.LabelEndAt!.Value, horizon.Classify(row.ForwardReturn!.Value))).ToArray();
                    var weights = EnsembleWeightSelection.Select(selectionRows, request.TechnicalWeights ?? [0, 0.25, 0.5, 0.75, 1],
                        fold.TestStart, request.MinimumWeightRows, request.MinimumWeightDates);
                    await SaveAsync(Path.Combine(directory, "ensemble.model.json"), weights, cancellationToken);
                    await SaveAsync(Path.Combine(directory, "weight-selection.json"), selectionRows, cancellationToken);
                    if (request.ProducerCalibrationMonths.HasValue)
                    {
                        (technical, fundamental) = await FitAsync(fold.TestStart.AddMonths(-request.ProducerCalibrationMonths.Value), fold.TestStart, string.Empty);
                    }
                    if (storeFactory is not null)
                    {
                        var store = storeFactory(horizon.TargetId);
                        await store.InitializeAsync(cancellationToken);
                        var repository = new FundamentalModelRepository(store);
                        var artifactId = await repository.StageAsync(fundamental, DateTimeOffset.UtcNow, cancellationToken);
                        fundamental = await repository.ReadAsync(artifactId, cancellationToken)
                            ?? throw new InvalidDataException("The staged fundamental model could not be reopened.");
                        await SaveAsync(Path.Combine(directory, "stored-model.json"), new
                        {
                            ArtifactId = artifactId,
                            ModelId = fundamental.Id,
                            Promotion = "NotRequested"
                        }, cancellationToken);
                    }
                    var technicalTest = new TechnicalTrendPredictor().PredictVariants(technical, test);
                    var fundamentalTest = new FundamentalPredictor().PredictMany(fundamental, test.Select(row => snapshots[(row.Symbol, row.AsOf)]).ToArray());
                    for (var index = 0; index < test.Length; index++)
                    {
                        var row = test[index];
                        var combined = new EnsemblePredictor().Predict(weights, TechnicalSignal(row, technicalTest[index].Selected), fundamentalTest[index].Signal);
                        observations.Add(new(row.Symbol, row.AsOf, row.LabelEndAt!.Value, fold.Id,
                            request.DevelopmentSymbols.Contains(row.Symbol) ? "Development" : "ExternalAsset", horizon.Name, horizon.TargetId,
                            horizon.Classify(row.ForwardReturn!.Value), technical.AssetTrainingFrequencies.GetValueOrDefault(row.Symbol) ?? technical.TrainingFrequencies,
                            technicalTest[index].Raw, technicalTest[index].Selected, fundamentalTest[index].RawProbabilities, fundamentalTest[index].Signal.Probabilities,
                            combined.Probabilities, weights.TechnicalWeight, technical.Id, fundamental.Id, snapshots[(row.Symbol, row.AsOf)].Id, combined.Mode));
                    }
                    // Operational coverage: excluded fundamental rows retain explicit technical-only service.
                    var coveredKeys = test.Select(row => (row.Symbol, row.AsOf)).ToHashSet();
                    var fallback = all.Where(row => row.AsOf >= fold.TestStart && row.AsOf < fold.TestEnd && !coveredKeys.Contains((row.Symbol, row.AsOf))).ToArray();
                    var fallbackProbabilities = new TechnicalTrendPredictor().PredictMany(technical, fallback);
                    await SaveAsync(Path.Combine(directory, "technical-fallbacks.json"), fallback.Select((row, index) => new
                    {
                        row.Symbol,
                        row.AsOf,
                        Mode = "TechnicalOnlyFallback",
                        Probabilities = fallbackProbabilities[index],
                        Reason = "FundamentalCoverage"
                    }).ToArray(), cancellationToken);
                    statuses.Add(new
                    {
                        Horizon = horizon.Name,
                        Fold = fold.Id,
                        Status = "Completed",
                        TestRows = test.Length,
                        FallbackRows = fallback.Length
                    });
                }
                catch (ArgumentException exception)
                {
                    statuses.Add(new
                    {
                        Horizon = horizon.Name,
                        Fold = fold.Id,
                        Status = "BlockedBySupportOrQualification",
                        Reason = exception.Message
                    });
                }
                await SaveAsync(Path.Combine(output, "status.json"), statuses, cancellationToken);
                Console.WriteLine($"{horizon.Name}/{fold.Id}: {observations.Count} cumulative paired forecasts");
            }
        }
        await SaveAsync(Path.Combine(output, "observations.json"), observations, cancellationToken);
        var evaluationFoldIds = request.Folds.Where(fold => !fold.IsOofHistoryOnly).Select(fold => fold.Id).ToHashSet(StringComparer.Ordinal);
        var summaries = observations.Where(row => evaluationFoldIds.Contains(row.Fold)).GroupBy(row => (row.Horizon, row.Cohort)).Select(group =>
        {
            ProbabilityMetrics Metrics(Func<FundamentalStudyObservation, double[]> probabilities)
            {
                var dates = group.GroupBy(row => row.DecisionAt).Select(date => ProbabilityMetrics.Compute(date.Select(probabilities).ToArray(), date.Select(row => row.Class).ToArray())).ToArray();
                return new(group.Count(), dates.Average(date => date.LogLoss), dates.Average(date => date.Brier), dates.Average(date => date.Accuracy));
            }
            var technical = Metrics(row => row.Technical);
            var combined = Metrics(row => row.Combined);
            var reference = Metrics(row => row.Reference);
            return new
            {
                group.Key.Horizon,
                group.Key.Cohort,
                Rows = group.Count(),
                Dates = group.Select(row => row.DecisionAt).Distinct().Count(),
                Reference = reference,
                TechnicalRaw = Metrics(row => row.TechnicalRaw),
                Technical = technical,
                FundamentalRaw = Metrics(row => row.FundamentalRaw),
                Fundamental = Metrics(row => row.Fundamental),
                Combined = combined,
                RelativeLogLossGain = 1 - combined.LogLoss / technical.LogLoss,
                RelativeBrierGain = 1 - combined.Brier / technical.Brier,
                DescriptiveVerdict = combined.LogLoss < technical.LogLoss && combined.Brier < technical.Brier ? "ImprovesBothScores" : "NoConsistentImprovement",
                BeatsReferenceBothScores = combined.LogLoss < reference.LogLoss && combined.Brier < reference.Brier,
                PredictiveValidation = "NotEstablished",
                Confirmation = "RetrospectiveReusedPriceCorpus"
            };
        }).ToArray();
        await SaveAsync(Path.Combine(output, "summary.json"), summaries, cancellationToken);
        if (request.LearnedFusion is not null)
        {
            await LearnedFusionStudy.RunAsync(output, request.LearnedFusion, Path.Combine(output, "learned-fusion"), cancellationToken);
        }
    }

    private static object Support(TechnicalMlRow[] rows, TechnicalTrendProtocol protocol) => new
    {
        Rows = rows.Length,
        Dates = rows.Select(row => row.AsOf).Distinct().Count(),
        ClassCounts = Enumerable.Range(0, protocol.ClassNames.Count).Select(label => rows.Count(row => protocol.Classify(row.ForwardReturn!.Value) == label)).ToArray(),
        KnowledgeThrough = rows.Length == 0 ? (DateTimeOffset?)null : rows.Max(row => row.LabelEndAt)
    };

    private static double[][] ScoreRawValidation(FundamentalModelArtifact model, FundamentalTrainingRow[] validation)
        => FundamentalValidationScoring.ScoreRaw(model, validation);

    private static async Task<FundamentalFactVersion[]> LoadFactsAsync(FundamentalStudyRequest request, byte[] manifestBytes, CancellationToken cancellationToken)
    {
        var manifest = JsonSerializer.Deserialize<FundamentalSourceCapture[]>(manifestBytes, Json)
            ?? throw new InvalidDataException("A retained source manifest is required.");
        var facts = new List<FundamentalFactVersion>();
        foreach (var capture in manifest.Where(item => request.Profile == "Macro" ? item.Path.StartsWith("macro/", StringComparison.Ordinal) : item.Path.StartsWith("sec/", StringComparison.Ordinal)))
        {
            if (capture.Status != "Captured")
            {
                throw new ArgumentException("The selected source corpus contains failed captures.");
            }
            var bytes = await File.ReadAllBytesAsync(Path.Combine(request.SourceDirectory, capture.Path), cancellationToken);
            if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(capture.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Retained source checksum mismatch.");
            }
            var text = System.Text.Encoding.UTF8.GetString(bytes);
            var observed = DateTimeOffset.Parse(capture.ObservedAt, CultureInfo.InvariantCulture);
            if (request.Profile == "Macro")
            {
                var segments = capture.Path.Split('/');
                facts.AddRange(FundamentalSourceParser.ParseAlfred(text, segments[1], DateOnly.ParseExact(Path.GetFileNameWithoutExtension(segments[2]), "yyyy-MM-dd", CultureInfo.InvariantCulture), observed, capture.Sha256));
            }
            else
            {
                var symbol = Path.GetFileName(capture.Path).Split('.')[0];
                if (!request.DevelopmentSymbols.Concat(request.ExternalSymbols).Contains(symbol, StringComparer.Ordinal))
                {
                    continue;
                }
                var cik = CorporateIssuerRegistry.Resolve(symbol, request.CorporateCiks);
                var calculations = await SecDebtCalculationFiles.ReadAsync(
                    capture.DebtCalculationManifestPath is null ? null : Path.Combine(request.SourceDirectory, capture.DebtCalculationManifestPath),
                    capture.DebtCalculationManifestSha256, capture.Sha256, cik, cancellationToken);
                facts.AddRange(FundamentalSourceParser.ParseSec(text, cik, observed, capture.Sha256,
                    debtCalculationSources: calculations));
            }
        }
        if (facts.Count == 0)
        {
            throw new ArgumentException("The selected profile has no qualified source facts.");
        }
        return facts.ToArray();
    }

    private static Dictionary<(string Symbol, DateTimeOffset Decision), FundamentalFeatureSnapshot> BuildSnapshots(
        FundamentalStudyRequest request, TechnicalMlSeries[] series, FundamentalFactVersion[] facts)
    {
        var snapshots = new Dictionary<(string Symbol, DateTimeOffset Decision), FundamentalFeatureSnapshot>();
        var macroCache = new Dictionary<DateTimeOffset, FundamentalFeatureSnapshot>();
        var sourceIndex = new FundamentalAsOfIndex(facts, request.KnowledgeMode);
        foreach (var item in series)
        {
            foreach (var frame in TechnicalFeatureBuilder.Build(item).Where(frame => !request.ObservationStart.HasValue || frame.AsOf >= request.ObservationStart.Value))
            {
                FundamentalFeatureSnapshot snapshot;
                if (request.Profile == "Macro")
                {
                    if (!macroCache.TryGetValue(frame.AsOf, out var cached))
                    {
                        cached = new MacroFeatureBuilder().Build("US-MACRO", frame.AsOf, sourceIndex.Read("US-MACRO", frame.AsOf), request.KnowledgeMode, request.MaximumFeatureAgeDays);
                        macroCache.Add(frame.AsOf, cached);
                    }
                    snapshot = cached with
                    {
                        Symbol = item.Symbol
                    };
                }
                else
                {
                    var cik = CorporateIssuerRegistry.Resolve(item.Symbol, request.CorporateCiks);
                    snapshot = new CorporateFeatureBuilder().Build(item.Symbol, cik, frame.AsOf, sourceIndex.Read(cik, frame.AsOf), request.KnowledgeMode,
                        request.MaximumFeatureAgeDays, request.Profile == CorporateFeatureProfiles.Eight ? CorporateFeatureProfiles.Eight : CorporateFeatureProfiles.Nine);
                }
                if (request.FundamentalFeatures is not null)
                {
                    var indices = request.FundamentalFeatures.Select(name => Array.IndexOf(snapshot.FeatureNames, name)).ToArray();
                    if (indices.Length == 0 || indices.Distinct().Count() != indices.Length || indices.Any(index => index < 0))
                    {
                        throw new ArgumentException("Selected fundamental features must form a declared nonempty schema subset.");
                    }
                    snapshot = snapshot with
                    {
                        FeatureNames = request.FundamentalFeatures.ToArray(),
                        Values = indices.Select(index => snapshot.Values[index]).ToArray(),
                        AgesDays = indices.Select(index => snapshot.AgesDays[index]).ToArray()
                    };
                }
                snapshot = snapshot with
                {
                    Id = FundamentalFeatureSnapshot.ComputeId(snapshot)
                };
                snapshot.Validate();
                snapshots.Add((item.Symbol, frame.AsOf), snapshot);
            }
        }
        return snapshots;
    }

    private static async Task SaveAsync<T>(string path, T value, CancellationToken cancellationToken)
    {
        // The campaign owns a new directory; checkpoints replace only this run's status file.
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(value, Json), cancellationToken);
    }

    private static JsonSerializerOptions CreateJson()
    {
        var options = new JsonSerializerOptions { WriteIndented = true, PropertyNameCaseInsensitive = true };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
