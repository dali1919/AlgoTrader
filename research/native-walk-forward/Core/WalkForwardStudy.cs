using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AlgoTrader.MachineLearning;
using AlgoTrader.Technical.ML;

namespace NativeWalkForward;

public static class WalkForwardStudy
{
    public static async Task RunAsync(WalkForwardSettings settings, TechnicalMlSeries[] series, string datasetId, string output)
    {
        if (Directory.Exists(output) || settings.EvaluationStart >= settings.EvaluationCutoff
            || settings.EvaluationCutoff > DateTimeOffset.UtcNow || settings.RefitMonths != 3 || settings.CalibrationYears != 2
            || !settings.Symbols.Order().SequenceEqual(series.Select(item => item.Symbol).Order())
            || series.Select(item => item.Symbol).Distinct().Count() != series.Length)
        {
            throw new ArgumentException("A new output, exact frozen panel and ordered registered quarterly schedule are required.");
        }
        Directory.CreateDirectory(output);
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
        async Task SaveAsync(string name, object value) => await File.WriteAllTextAsync(Path.Combine(output, name), JsonSerializer.Serialize(value, options));
        await SaveAsync("settings.json", settings);
        await SaveAsync("source-series.json", series);
        await using var observations = new StreamWriter(Path.Combine(output, "observations.jsonl"));
        var cells = new List<object>();
        foreach (var declared in settings.Horizons)
        {
            var protocol = new TechnicalTrendProtocol(declared.Name, declared.HorizonSessions, declared.Boundaries);
            protocol.Validate();
            var rows = series.SelectMany(item => TechnicalMlDataset.Build(item, protocol.ReturnProtocol)).ToArray();
            for (var start = settings.EvaluationStart; start < settings.EvaluationCutoff; start = start.AddMonths(settings.RefitMonths))
            {
                var end = start.AddMonths(settings.RefitMonths);
                end = end > settings.EvaluationCutoff ? settings.EvaluationCutoff : end;
                var calibration = start.AddYears(-settings.CalibrationYears);
                var split = TechnicalMlSplit.Create(rows, calibration, start, end, settings.EvaluationCutoff);
                var mature = split.Test.Where(row => row.ForwardReturn.HasValue && row.LabelEndAt <= settings.EvaluationCutoff).ToArray();
                var fold = start.ToString("yyyyMMdd");
                var support = new
                {
                    train = Counts(split.Train, protocol), calibration = Counts(split.Calibration, protocol),
                    trainRows = split.Train.Length, calibrationRows = split.Calibration.Length, matureTestRows = mature.Length,
                    unmaturedTestRows = split.Test.Length - mature.Length, calibrationStart = calibration, testStart = start, testEnd = end,
                    trainMembershipSha256 = Membership(split.Train, protocol), calibrationMembershipSha256 = Membership(split.Calibration, protocol),
                    testMembershipSha256 = Membership(mature, protocol)
                };
                await SaveAsync($"{declared.Name}-{fold}-partitions.json", new
                {
                    support,
                    train = Members(split.Train, protocol), calibration = Members(split.Calibration, protocol), test = Members(mature, protocol)
                });
                foreach (var algorithmName in settings.Algorithms)
                {
                    var algorithm = Enum.Parse<TechnicalMlAlgorithm>(algorithmName);
                    var id = $"{declared.Name}-{fold}-{algorithmName}";
                    if (mature.Length == 0)
                    {
                        cells.Add(new { id, status = "NoMatureLabels", support });
                    }
                    else if (Counts(split.Train, protocol).Any(count => count < protocol.MinimumClassSupport)
                        || Counts(split.Calibration, protocol).Any(count => count < protocol.MinimumClassSupport))
                    {
                        cells.Add(new { id, status = "InsufficientClassSupport", support });
                    }
                    else
                    {
                        var model = new TechnicalTrendTrainer().Train(split, protocol, algorithm, datasetId);
                        await SaveAsync(id + ".model.json", model);
                        var restored = JsonSerializer.Deserialize<TechnicalTrendModel>(await File.ReadAllTextAsync(Path.Combine(output, id + ".model.json")), options)
                            ?? throw new InvalidDataException("Saved model cannot be reopened.");
                        if (restored.Id != TechnicalTrendModel.ComputeId(restored) || restored.TrainingKnowledgeThrough >= calibration
                            || restored.CalibrationKnowledgeThrough >= start)
                        {
                            throw new InvalidDataException("Reopened model violates identity or purged knowledge boundaries.");
                        }
                        var predictions = new TechnicalTrendPredictor().PredictVariants(restored, mature);
                        var momentum = MomentumReference.Fit(split.Train, protocol, calibration);
                        for (var index = 0; index < mature.Length; index++)
                        {
                            var row = mature[index];
                            var values = predictions[index];
                            var frequency = restored.AssetTrainingFrequencies.GetValueOrDefault(row.Symbol) ?? restored.TrainingFrequencies;
                            var reference = momentum.Predict(row);
                            var label = protocol.Classify(row.ForwardReturn!.Value);
                            ProbabilityMetrics.Score(values.Selected, label);
                            ProbabilityMetrics.Score(frequency, label);
                            ProbabilityMetrics.Score(reference, label);
                            await observations.WriteLineAsync(JsonSerializer.Serialize(new WalkForwardPrediction(row.Symbol, row.AsOf,
                                row.LabelEndAt!.Value, label, row.ForwardReturn.Value, row.Features[11], declared.Name, declared.HorizonSessions,
                                fold, algorithmName, restored.Id, restored.TrainingKnowledgeThrough, restored.CalibrationKnowledgeThrough,
                                row.SourceSha256, values.Selected, frequency, reference, values.Raw, values.Calibrated), new JsonSerializerOptions(JsonSerializerDefaults.Web)));
                        }
                        cells.Add(new { id, status = "Evaluated", support, modelId = restored.Id, restored.TrainingKnowledgeThrough,
                            restored.CalibrationKnowledgeThrough, restored.CalibrationInverseTemperature });
                    }
                    await observations.FlushAsync();
                    await SaveAsync("cells.json", cells);
                    Console.WriteLine(id + " completed");
                }
            }
        }
    }

    private static int[] Counts(TechnicalMlRow[] rows, TechnicalTrendProtocol protocol) => Enumerable.Range(0, 5)
        .Select(label => rows.Count(row => row.ForwardReturn.HasValue && protocol.Classify(row.ForwardReturn.Value) == label)).ToArray();

    private static string[] Members(TechnicalMlRow[] rows, TechnicalTrendProtocol protocol) => rows.Select(row =>
        $"{row.Symbol}|{row.AsOf:O}|{row.LabelEndAt:O}|{protocol.Classify(row.ForwardReturn!.Value)}").Order(StringComparer.Ordinal).ToArray();

    private static string Membership(TechnicalMlRow[] rows, TechnicalTrendProtocol protocol) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', Members(rows, protocol)))));
}
