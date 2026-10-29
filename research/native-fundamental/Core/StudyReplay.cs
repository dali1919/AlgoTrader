using System.Security.Cryptography;
using System.Text.Json;
using AlgoTrader.Fundamental.Features;
using AlgoTrader.MachineLearning;
using AlgoTrader.Technical.ML;
using NativeWalkForward;

namespace NativeFundamental;

public static class StudyReplay
{
    public static async Task VerifyAsync(string root, string baseline)
    {
        var registration = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(root, "registration.json"))).RootElement;
        var sourceBytes = await File.ReadAllBytesAsync(Path.Combine(baseline, "source-series.json"));
        if (Convert.ToHexString(SHA256.HashData(sourceBytes)) != registration.GetProperty("sourceSeriesSha256").GetString()
            || Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(Path.Combine(root, "protocol.json")))) != registration.GetProperty("protocolSha256").GetString())
        {
            throw new InvalidDataException("Replay input bytes differ from registered evidence.");
        }
        var series = JsonSerializer.Deserialize<TechnicalMlSeries[]>(sourceBytes, ResearchJson.Options)
            ?? throw new InvalidDataException("Missing native price series.");
        var specification = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(root, "protocol.json"))).RootElement;
        var horizon = registration.TryGetProperty("horizon", out var declared) ? declared.GetString() : null;
        var protocol = CorporateHorizon.Resolve(specification, horizon);
        var rows = series.SelectMany(item => TechnicalMlDataset.Build(item, protocol.ReturnProtocol)).ToArray();
        var snapshots = new Dictionary<(string Symbol, DateTimeOffset AsOf), (string OriginalId, FundamentalFeatureSnapshot Compact)>();
        await using (var source = File.OpenRead(Path.Combine(root, "feature-snapshots.json")))
        {
            await foreach (var snapshot in JsonSerializer.DeserializeAsyncEnumerable<FundamentalFeatureSnapshot>(source, ResearchJson.Options))
            {
                if (snapshot is null || snapshot.KnowledgeMode != FundamentalKnowledgeMode.HistoricalReconstruction)
                {
                    throw new InvalidDataException("Explicit reconstructed source knowledge is required.");
                }
                snapshot.Validate();
                // Validate full provenance before releasing repeated dependencies; preserve original IDs for row-membership replay.
                var compact = snapshot with { Id = string.Empty, Dependencies = [] };
                compact = compact with { Id = FundamentalFeatureSnapshot.ComputeId(compact) };
                snapshots.Add((snapshot.Symbol, snapshot.DecisionAt), (snapshot.Id, compact));
            }
        }
        var observations = ResearchJson.Decode<CorporateObservation[]>(await File.ReadAllTextAsync(Path.Combine(root, "observations.json")));
        var lookup = observations.ToDictionary(row => (row.Symbol, row.AsOf));
        var replayed = new Dictionary<string, List<(double[] Probabilities, int Class)>>();
        var maximumError = 0d;
        var verified = 0;
        var cutoff = DateTimeOffset.Parse("2026-10-29T00:00:00Z");
        var first = DateTimeOffset.Parse("2025-01-01T00:00:00Z");
        foreach (var testStart in Enumerable.Range(0, 8).Select(index => first.AddMonths(index * 3)))
        {
            var end = testStart.AddMonths(3) > cutoff ? cutoff : testStart.AddMonths(3);
            var split = TechnicalMlSplit.Create(rows, testStart.AddYears(-2), testStart, end, cutoff);
            var fold = testStart.ToString("yyyyMMdd");
            if (CorporateHorizon.Status(split) == "NoMatureLabels")
            {
                continue;
            }
            var transform = ResearchJson.Decode<CorporateTransform>(await File.ReadAllTextAsync(Path.Combine(root, fold + "-preprocessor.json")));
            var refitted = CorporateTransform.Fit(split.Train.Select(row => snapshots[(row.Symbol, row.AsOf)].Compact).ToArray());
            if (MlContentIdentity.Compute(transform) != MlContentIdentity.Compute(refitted))
            {
                throw new InvalidDataException("Preprocessing no longer matches training-only empirical statistics.");
            }
            var native = ResearchJson.Decode<TechnicalTrendModel>(await File.ReadAllTextAsync(Path.Combine(baseline, $"{protocol.Name}-{fold}-LightGbm.model.json")));
            foreach (var row in split.Test)
            {
                var observation = lookup[(row.Symbol, row.AsOf)];
                if (observation.Class != protocol.Classify(row.ForwardReturn!.Value) || observation.LabelEndAt != row.LabelEndAt
                    || observation.SourceSha256 != row.SourceSha256 || observation.SnapshotId != snapshots[(row.Symbol, row.AsOf)].OriginalId
                    || observation.NativeModelId != native.Id || observation.Fold != fold)
                {
                    throw new InvalidDataException("Saved observation differs from replayed native target/source identity.");
                }
            }
            foreach (var variant in new[] { "Technical", "TechnicalAvailability", "Corporate", "Combined" })
            {
                AugmentedRow[] Convert(TechnicalMlRow[] input) => input.Select(row =>
                {
                    var snapshot = snapshots[(row.Symbol, row.AsOf)];
                    var corporate = transform.Apply(snapshot.Compact);
                    var features = variant switch
                    {
                        "Technical" => row.Features,
                        "Corporate" => corporate,
                        "TechnicalAvailability" => row.Features.Concat(corporate.Skip(9)).ToArray(),
                        _ => row.Features.Concat(corporate).ToArray()
                    };
                    return new AugmentedRow(row.Symbol, row.AsOf, row.LabelEndAt!.Value, protocol.Classify(row.ForwardReturn!.Value), features, snapshot.OriginalId);
                }).ToArray();
                var model = ResearchJson.Decode<AugmentedModel>(await File.ReadAllTextAsync(Path.Combine(root, fold + "-" + variant + ".model.json")));
                if (model.TrainingSha256 != MlContentIdentity.Compute(Convert(split.Train)) || model.CalibrationSha256 != MlContentIdentity.Compute(Convert(split.Calibration))
                    || model.TrainingKnowledgeThrough >= testStart.AddYears(-2) || model.CalibrationKnowledgeThrough >= testStart)
                {
                    throw new InvalidDataException("Frozen model training/calibration memberships differ from replay.");
                }
                if (protocol.Name != "Short" && (model.TargetId != protocol.TargetId || model.HorizonSessions != protocol.HorizonSessions))
                {
                    throw new InvalidDataException("Replayed model belongs to another horizon or return target.");
                }
                var test = Convert(split.Test);
                var actual = LightGbmAdapter.Predict(model, test, model.TargetId is null ? null : protocol);
                if (!replayed.ContainsKey(variant))
                {
                    replayed.Add(variant, []);
                }
                for (var index = 0; index < test.Length; index++)
                {
                    var observation = lookup[(test[index].Symbol, test[index].AsOf)];
                    var expected = variant switch
                    {
                        "Technical" => observation.Technical,
                        "TechnicalAvailability" => observation.TechnicalAvailability,
                        "Corporate" => observation.Corporate,
                        _ => observation.Combined
                    };
                    if (observation.ModelIds[variant] != model.Id || expected.Length != 5)
                    {
                        throw new InvalidDataException("Forecast ownership differs from the retained model identity.");
                    }
                    maximumError = Math.Max(maximumError, actual[index].Select((value, label) => Math.Abs(value - expected[label])).Max());
                    replayed[variant].Add((actual[index], test[index].Class));
                }
            }
            verified += split.Test.Length;
        }
        if (maximumError > 1e-12 || verified != observations.Length)
        {
            throw new InvalidDataException("Forecast replay or full original support differs from the issued study.");
        }
        var result = new
        {
            status = "Verified", horizon = protocol.Name, targetId = protocol.TargetId, horizonSessions = protocol.HorizonSessions,
            verifiedObservationsPerVariant = verified, predictions = verified * 4,
            maximumProbabilityError = maximumError, preprocessing = "TrainingOnlyReplayPassed", provenance = "AllSnapshotIdentitiesValidated",
            metrics = replayed.ToDictionary(pair => pair.Key, pair => new
            {
                logLoss = pair.Value.Average(row => ProbabilityMetrics.Score(row.Probabilities, row.Class).LogLoss),
                brier = pair.Value.Average(row => ProbabilityMetrics.Score(row.Probabilities, row.Class).Brier)
            })
        };
        await using var output = new FileStream(Path.Combine(root, "verification.json"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await JsonSerializer.SerializeAsync(output, result, ResearchJson.Options);
        Console.WriteLine(verified + " observations per variant replayed; max probability error " + maximumError);
    }
}
