using System.Security.Cryptography;
using AlgoTrader.MachineLearning;
using AlgoTrader.Technical.ML;
using NativeFundamental;
using NativeWalkForward;

namespace ScopeStudy;

public static class StudyRunner
{
    public static async Task RunAsync(string horizon, string input, string output, string frozenLock)
    {
        if (Directory.Exists(output))
        {
            throw new ArgumentException("A new output directory is required.");
        }
        var target = StudyTarget.Resolve(horizon);
        var locked = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(frozenLock)).RootElement;
        var bytes = await File.ReadAllBytesAsync(input);
        var checksum = Convert.ToHexString(SHA256.HashData(bytes));
        if (!checksum.Equals(locked.GetProperty("inputs").GetProperty(horizon).GetString(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Frozen input checksum mismatch.");
        }
        var rows = (await File.ReadAllLinesAsync(input)).Select(ResearchJson.Decode<PreparedRow>)
            .OrderBy(row => row.AsOf).ThenBy(row => row.Symbol, StringComparer.Ordinal).ToArray();
        StudyAdmission.Validate(rows);
        StudyTarget.ValidateRows(target, rows);
        var classes = rows.ToDictionary(row => row, row => row.ForwardReturn.HasValue ? target.Classify(row.ForwardReturn.Value) : (int?)null);
        var allowed = locked.GetProperty("symbols").EnumerateArray().Select(value => value.GetString()!).ToHashSet();
        if (!rows.Select(row => row.Symbol).ToHashSet().SetEquals(allowed))
        {
            throw new InvalidDataException("All and only the requested issuers must be represented.");
        }
        var cutoff = DateTimeOffset.Parse("2026-10-29T00:00:00Z");
        Directory.CreateDirectory(output);
        async Task SaveAsync<T>(string name, T value) => await File.WriteAllTextAsync(Path.Combine(output, name), ResearchJson.Encode(value));
        await SaveAsync("registration.json", new { horizon, checksum, frozenLock = locked.Clone(), startedAt = DateTimeOffset.UtcNow,
            mode = "ExploratoryHistoricalReconstruction", certifiedUniverse = false, productionActivation = false });
        await using var predictions = new StreamWriter(new FileStream(Path.Combine(output, "predictions.jsonl"), FileMode.CreateNew));
        var folds = new List<object>();
        var nativeParityDone = false;
        var modelFits = 0;
        for (var testStart = DateTimeOffset.Parse("2014-01-01T00:00:00Z"); testStart < cutoff; testStart = testStart.AddMonths(3))
        {
            var testEnd = testStart.AddMonths(3) < cutoff ? testStart.AddMonths(3) : cutoff;
            var calibrationStart = testStart.AddYears(-2);
            var fitting = rows.Where(row => row.AsOf < calibrationStart && row.LabelEndAt < calibrationStart).ToArray();
            var calibration = rows.Where(row => row.AsOf >= calibrationStart && row.AsOf < testStart && row.LabelEndAt < testStart).ToArray();
            var test = rows.Where(row => row.AsOf >= testStart && row.AsOf < testEnd).ToArray();
            var fitCounts = Enumerable.Range(0, 5).Select(label => fitting.Count(row => classes[row] == label)).ToArray();
            var calibrationCounts = Enumerable.Range(0, 5).Select(label => calibration.Count(row => classes[row] == label)).ToArray();
            var reason = test.Length == 0 ? "NoDecisionRows" : fitting.Length < 1000 || calibration.Length < 250
                || fitting.Select(row => row.AsOf).Distinct().Count() < 252 || calibration.Select(row => row.AsOf).Distinct().Count() < 126
                ? "InsufficientRowsOrDates" : fitCounts.Min() < 10 || calibrationCounts.Min() < 10 ? "InsufficientFiveClassSupport" : null;
            var fold = testStart.ToString("yyyyMMdd");
            if (reason is not null)
            {
                folds.Add(new { fold, status = reason, fittingRows = fitting.Length, calibrationRows = calibration.Length, testRows = test.Length, fitCounts, calibrationCounts });
                await SaveAsync("folds.json", folds);
                Console.WriteLine(horizon + " " + fold + " refused: " + reason);
                continue;
            }
            var transform = CompleteCorporateTransform.Fit(fitting);
            await SaveAsync(fold + "-corporate-transform.json", transform);
            AugmentedRow[] ConvertRows(PreparedRow[] source, string variant) => source.Select(row => new AugmentedRow(
                row.Symbol, row.AsOf, row.LabelEndAt ?? row.AsOf.AddTicks(1), classes[row] ?? 0, variant switch
                {
                    "Technical" => row.Technical,
                    "Fundamental" => transform.Apply(row.Fundamental),
                    _ => row.Technical.Concat(transform.Apply(row.Fundamental)).ToArray()
                }, row.FundamentalSnapshotAtIntervalStart + ":" + row.SourceSha256)).ToArray();
            var scores = new Dictionary<string, double[][]>();
            var identities = new Dictionary<string, string>();
            var temperatures = new Dictionary<string, double>();
            foreach (var variant in new[] { "Technical", "Fundamental", "Combined" })
            {
                var names = variant switch
                {
                    "Technical" => TechnicalMlDataset.FeatureNames.ToArray(),
                    "Fundamental" => CorporateSnapshots.Names,
                    _ => TechnicalMlDataset.FeatureNames.Concat(CorporateSnapshots.Names).ToArray()
                };
                var model = LightGbmAdapter.Train(ConvertRows(fitting, variant), ConvertRows(calibration, variant), calibrationStart, testStart, variant, names, target);
                modelFits++;
                await SaveAsync(fold + "-" + variant + ".model.json", model);
                var restored = ResearchJson.Decode<AugmentedModel>(await File.ReadAllTextAsync(Path.Combine(output, fold + "-" + variant + ".model.json")));
                scores[variant] = LightGbmAdapter.Predict(restored, ConvertRows(test, variant), target);
                identities[variant] = model.Id;
                temperatures[variant] = model.InverseTemperature;
            }
            TechnicalMlRow NativeRow(PreparedRow row) => new(row.Symbol, row.AsOf, row.Technical, row.LabelEndAt,
                row.ForwardReturn, row.ForwardReturn.HasValue ? row.ForwardReturn > 0 : null,
                row.AssetNetReturn ?? row.ForwardReturn, row.BenchmarkReturn, row.SourceSha256);
            var nativeFitting = fitting.Select(NativeRow).ToArray();
            var momentum = MomentumReference.Fit(nativeFitting, target, calibrationStart);
            if (!nativeParityDone)
            {
                var nativeSplit = new TechnicalMlSplit(nativeFitting, calibration.Select(NativeRow).ToArray(), test.Select(NativeRow).ToArray(), calibrationStart, testStart);
                var native = new TechnicalTrendTrainer().Train(nativeSplit, target, TechnicalMlAlgorithm.LightGbm, checksum);
                modelFits++;
                var probabilities = new TechnicalTrendPredictor().PredictMany(native, nativeSplit.Test);
                var error = probabilities.SelectMany((values, index) => values.Select((value, label) => Math.Abs(value - scores["Technical"][index][label]))).Max();
                await SaveAsync("native-parity.json", new { fold, rows = test.Length, maximumProbabilityError = error, tolerance = 1e-12 });
                await SaveAsync("native-parity.model.json", native);
                if (error > 1e-12)
                {
                    throw new InvalidDataException("The technical adapter must reproduce native probabilities.");
                }
                nativeParityDone = true;
            }
            double[] Frequencies(IEnumerable<PreparedRow> observations)
            {
                var counts = Enumerable.Repeat(1d, 5).ToArray();
                foreach (var row in observations)
                {
                    counts[classes[row]!.Value]++;
                }
                return counts.Select(value => value / counts.Sum()).ToArray();
            }
            var frequency = Frequencies(fitting);
            var assetFrequency = fitting.GroupBy(row => row.Symbol).ToDictionary(group => group.Key, Frequencies);
            for (var index = 0; index < test.Length; index++)
            {
                var row = test[index];
                await predictions.WriteLineAsync(ResearchJson.Encode(new
                {
                    row.Symbol, row.Segment, row.AsOf, row.LabelEndAt, row.ForwardReturn, row.AssetNetReturn, row.BenchmarkReturn, actual = classes[row], fold,
                    row.FundamentalSnapshotAtIntervalStart, row.SourceSha256, modelIds = identities,
                    technical = scores["Technical"][index], fundamental = scores["Fundamental"][index], combined = scores["Combined"][index],
                    frequency, assetFrequency = assetFrequency.GetValueOrDefault(row.Symbol) ?? frequency, momentum = momentum.Predict(NativeRow(row))
                }));
            }
            await predictions.FlushAsync();
            string Membership(PreparedRow[] members) => MlContentIdentity.Compute(members.Select(row => new
            {
                row.Symbol, row.AsOf, row.LabelEndAt, row.FundamentalSnapshotAtIntervalStart, row.SourceSha256
            }).ToArray());
            folds.Add(new { fold, status = "Evaluated", calibrationStart, testStart, testEnd, fittingRows = fitting.Length,
                calibrationRows = calibration.Length, testRows = test.Length, fitCounts, calibrationCounts,
                fittingKnowledgeThrough = fitting.Max(row => row.LabelEndAt), calibrationKnowledgeThrough = calibration.Max(row => row.LabelEndAt),
                trainingMembershipSha256 = Membership(fitting), calibrationMembershipSha256 = Membership(calibration), testMembershipSha256 = Membership(test),
                modelIds = identities, temperatures });
            await SaveAsync("folds.json", folds);
            Console.WriteLine(horizon + " " + fold + " evaluated " + test.Length + " paired rows");
        }
        await SaveAsync("completed.json", new { completedAt = DateTimeOffset.UtcNow, nativeParityDone, horizon, checksum, modelFits });
    }
}
