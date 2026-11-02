using System.Security.Cryptography;
using System.Text.Json;
using AlgoTrader.Fundamental.Features;
using AlgoTrader.Fundamental.Sources;
using AlgoTrader.MachineLearning;
using AlgoTrader.Technical.ML;
using NativeWalkForward;

namespace NativeFundamental;

public static class CorporateStudy
{
    public static async Task RunAsync(string protocolPath, string baselineRoot, string sourceRoot, string output, string registrationCommit, string? horizonName = null)
    {
        if (Directory.Exists(output) || registrationCommit.Length != 40 || !registrationCommit.All(Uri.IsHexDigit))
        {
            throw new ArgumentException("A new output directory and explicit registered protocol commit are required.");
        }
        var protocolBytes = await File.ReadAllBytesAsync(protocolPath);
        var specification = JsonDocument.Parse(protocolBytes).RootElement;
        var sourceManifest = await File.ReadAllBytesAsync(Path.Combine(sourceRoot, "manifest.json"));
        var sourceSeriesBytes = await File.ReadAllBytesAsync(Path.Combine(baselineRoot, "source-series.json"));
        var series = JsonSerializer.Deserialize<TechnicalMlSeries[]>(sourceSeriesBytes, ResearchJson.Options)
            ?? throw new InvalidDataException("Missing original native price series.");
        var symbols = specification.GetProperty("symbols").EnumerateArray().Select(value => value.GetString()!).ToArray();
        var datasetId = specification.GetProperty("datasetId").GetString()!;
        var start = specification.GetProperty("evaluationStart").GetDateTimeOffset();
        var cutoff = specification.GetProperty("evaluationCutoff").GetDateTimeOffset();
        var protocol = CorporateHorizon.Resolve(specification, horizonName);
        if (!Convert.ToHexString(SHA256.HashData(sourceManifest)).Equals(specification.GetProperty("sourceManifestSha256").GetString(), StringComparison.OrdinalIgnoreCase)
            || start != DateTimeOffset.Parse("2025-01-01T00:00:00Z") || cutoff != DateTimeOffset.Parse("2026-10-29T00:00:00Z")
            || series.Length != 16 || !series.Select(item => item.Symbol).Order().SequenceEqual(symbols.Order())
            || series.Any(item => item.Currency != "USD" || item.PriceConvention != "SplitAdjustedOHLCNoDividends" || item.Bars.Any(bar => bar.AvailableAt > cutoff)))
        {
            throw new InvalidDataException("The registered source manifest, exact native panel and original maturity cutoff are required.");
        }
        Directory.CreateDirectory(output);
        async Task SaveAsync<T>(string name, T value)
        {
            await using var destination = new FileStream(Path.Combine(output, name), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await JsonSerializer.SerializeAsync(destination, value, ResearchJson.Options);
        }
        await SaveAsync("registration.json", new
        {
            protocolCommit = registrationCommit, protocolSha256 = Convert.ToHexString(SHA256.HashData(protocolBytes)),
            sourceManifestSha256 = Convert.ToHexString(SHA256.HashData(sourceManifest)),
            sourceSeriesSha256 = Convert.ToHexString(SHA256.HashData(sourceSeriesBytes)), datasetId,
            horizon = protocol.Name, horizonSessions = protocol.HorizonSessions, targetId = protocol.TargetId,
            startedAt = DateTimeOffset.UtcNow, temporalMode = "HistoricalReconstruction", predictiveValidation = "NotEstablished"
        });
        await File.WriteAllBytesAsync(Path.Combine(output, "protocol.json"), protocolBytes);
        var rows = series.SelectMany(item => TechnicalMlDataset.Build(item, protocol.ReturnProtocol)).ToArray();
        var snapshots = new Dictionary<(string Symbol, DateTimeOffset AsOf), FundamentalFeatureSnapshot>();
        var manifest = JsonDocument.Parse(sourceManifest).RootElement.EnumerateArray().ToArray();
        if (manifest.Length != 16 || !manifest.Select(item => item.GetProperty("symbol").GetString()).Order().SequenceEqual(symbols.Order()))
        {
            throw new InvalidDataException("A captured source for every retained issuer is required.");
        }
        var sourceFacts = new List<FundamentalFactVersion>();
        foreach (var capture in manifest)
        {
            var symbol = capture.GetProperty("symbol").GetString()!;
            var cik = capture.GetProperty("cik").GetString()!;
            var bytes = await File.ReadAllBytesAsync(Path.Combine(sourceRoot, symbol + ".json"));
            if (capture.GetProperty("status").GetString() != "Captured"
                || specification.GetProperty("issuers").GetProperty(symbol).GetString() != cik
                || !Convert.ToHexString(SHA256.HashData(bytes)).Equals(capture.GetProperty("sha256").GetString(), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("SEC issuer identity or retained source hash is inconsistent.");
            }
            var calculations = await SecDebtCalculationFiles.ReadAsync(
                capture.TryGetProperty("debtCalculationManifestPath", out var path) ? Path.Combine(sourceRoot, path.GetString()!) : null,
                capture.TryGetProperty("debtCalculationManifestSha256", out var checksum) ? checksum.GetString() : null,
                capture.GetProperty("sha256").GetString()!, cik);
            var facts = FundamentalSourceParser.ParseSec(System.Text.Encoding.UTF8.GetString(bytes), cik,
                capture.GetProperty("observedAt").GetDateTimeOffset(), capture.GetProperty("sha256").GetString()!,
                debtCalculationSources: calculations);
            sourceFacts.AddRange(facts);
            foreach (var snapshot in CorporateSnapshots.Build(symbol, cik, rows.Where(row => row.Symbol == symbol).Select(row => row.AsOf).ToArray(), facts))
            {
                snapshots.Add((symbol, snapshot.DecisionAt), snapshot);
            }
            Console.WriteLine(symbol + " corporate snapshots qualified");
        }
        await SaveAsync("source-facts.json", sourceFacts);
        await SaveAsync("feature-snapshots.json", snapshots.Values.ToArray());
        await SaveAsync("coverage.json", symbols.Select(symbol => new
        {
            symbol, rows = snapshots.Values.Count(value => value.Symbol == symbol),
            factors = CorporateSnapshots.Names.Select((name, index) => new
            {
                name, observed = snapshots.Values.Count(value => value.Symbol == symbol && value.Values[index].HasValue)
            }).ToArray()
        }).ToArray());
        if (snapshots.Values.Any(snapshot => !snapshot.HasQualifiedDebt()))
        {
            throw new InvalidDataException("The registered corporate cohort contains unqualified debt. Qualify its sources and register an eligible cohort before fitting.");
        }
        var observations = new List<CorporateObservation>();
        var folds = new List<object>();
        foreach (var testStart in Enumerable.Range(0, 8).Select(index => start.AddMonths(index * 3)))
        {
            var testEnd = testStart.AddMonths(3) > cutoff ? cutoff : testStart.AddMonths(3);
            var calibrationStart = testStart.AddYears(-2);
            var split = TechnicalMlSplit.Create(rows, calibrationStart, testStart, testEnd, cutoff);
            var fold = testStart.ToString("yyyyMMdd");
            if (CorporateHorizon.Status(split) == "NoMatureLabels")
            {
                folds.Add(new { fold, status = "NoMatureLabels", testStart, testEnd, horizon = protocol.Name, testRows = 0 });
                Console.WriteLine(protocol.Name + "/" + fold + " NoMatureLabels; no model fitted");
                continue;
            }
            var native = ResearchJson.Decode<TechnicalTrendModel>(await File.ReadAllTextAsync(Path.Combine(baselineRoot, $"{protocol.Name}-{fold}-LightGbm.model.json")));
            var expectedDataset = MlContentIdentity.Compute(new { datasetVersion = datasetId, protocol = protocol.Freeze(), split.Train, split.Calibration });
            if (native.Id != TechnicalTrendModel.ComputeId(native) || native.Algorithm != TechnicalMlAlgorithm.LightGbm
                || native.DatasetSha256 != expectedDataset || native.TrainingKnowledgeThrough >= calibrationStart || native.CalibrationKnowledgeThrough >= testStart)
            {
                throw new InvalidDataException("Retained native control does not match the original exact purged partition.");
            }
            var corporateTransform = CorporateTransform.Fit(split.Train.Select(row => snapshots[(row.Symbol, row.AsOf)]).ToArray());
            await SaveAsync(fold + "-preprocessor.json", corporateTransform);
            string[] Names(string variant)
            {
                var corporate = CorporateSnapshots.Names.Concat(CorporateSnapshots.Names.Select(name => name + "Observed"))
                    .Concat(CorporateSnapshots.Names.Select(name => name + "Age"));
                return variant switch
                {
                    "Technical" => TechnicalMlDataset.FeatureNames.ToArray(),
                    "Corporate" => corporate.ToArray(),
                    "TechnicalAvailability" => TechnicalMlDataset.FeatureNames.Concat(corporate.Skip(9)).ToArray(),
                    _ => TechnicalMlDataset.FeatureNames.Concat(corporate).ToArray()
                };
            }
            AugmentedRow[] Convert(TechnicalMlRow[] source, string variant) => source.Select(row =>
            {
                var snapshot = snapshots[(row.Symbol, row.AsOf)];
                var corporate = corporateTransform.Apply(snapshot);
                var features = variant switch
                {
                    "Technical" => row.Features,
                    "Corporate" => corporate,
                    "TechnicalAvailability" => row.Features.Concat(corporate.Skip(9)).ToArray(),
                    _ => row.Features.Concat(corporate).ToArray()
                };
                return new AugmentedRow(row.Symbol, row.AsOf, row.LabelEndAt!.Value, protocol.Classify(row.ForwardReturn!.Value), features, snapshot.Id);
            }).ToArray();
            var forecasts = new Dictionary<string, double[][]>();
            var modelIds = new Dictionary<string, string>();
            foreach (var variant in new[] { "Technical", "TechnicalAvailability", "Corporate", "Combined" })
            {
                var training = Convert(split.Train, variant);
                var calibration = Convert(split.Calibration, variant);
                var test = Convert(split.Test, variant);
                var model = LightGbmAdapter.Train(training, calibration, calibrationStart, testStart, variant, Names(variant), horizonName is null ? null : protocol);
                await SaveAsync(fold + "-" + variant + ".model.json", model);
                model = ResearchJson.Decode<AugmentedModel>(await File.ReadAllTextAsync(Path.Combine(output, fold + "-" + variant + ".model.json")));
                forecasts[variant] = LightGbmAdapter.Predict(model, test, model.TargetId is null ? null : protocol);
                modelIds[variant] = model.Id;
                if (variant == "Technical")
                {
                    var reference = new TechnicalTrendPredictor().PredictMany(native, split.Test);
                    var error = forecasts[variant].SelectMany((values, index) => values.Select((value, label) => Math.Abs(value - reference[index][label]))).Max();
                    if (error > 1e-12)
                    {
                        throw new InvalidDataException("Dynamic technical control failed native probability parity.");
                    }
                }
            }
            var momentum = MomentumReference.Fit(split.Train, protocol, calibrationStart);
            for (var index = 0; index < split.Test.Length; index++)
            {
                var row = split.Test[index];
                observations.Add(new(row.Symbol, row.AsOf, row.LabelEndAt!.Value, protocol.Classify(row.ForwardReturn!.Value), fold,
                    snapshots[(row.Symbol, row.AsOf)].Id, row.SourceSha256!, native.Id, modelIds,
                    forecasts["Technical"][index], forecasts["TechnicalAvailability"][index], forecasts["Corporate"][index], forecasts["Combined"][index],
                    native.AssetTrainingFrequencies.GetValueOrDefault(row.Symbol) ?? native.TrainingFrequencies, momentum.Predict(row)));
            }
            folds.Add(new
            {
                fold, status = "Evaluated", horizon = protocol.Name, horizonSessions = protocol.HorizonSessions, targetId = protocol.TargetId,
                calibrationStart, testStart, testEnd, nativeModelId = native.Id, modelIds,
                trainRows = split.Train.Length, calibrationRows = split.Calibration.Length, testRows = split.Test.Length,
                trainingMembershipSha256 = MlContentIdentity.Compute(split.Train), calibrationMembershipSha256 = MlContentIdentity.Compute(split.Calibration),
                testMembershipSha256 = MlContentIdentity.Compute(split.Test), nativeProbabilityParity = "Passed1e-12"
            });
            Console.WriteLine(fold + " all four variants evaluated");
        }
        await SaveAsync("folds.json", folds);
        await SaveAsync("observations.json", observations);
        Console.WriteLine(observations.Count + " exactly paired predictions per variant");
    }
}
