using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using AlgoTrader.Ensemble.ML;
using AlgoTrader.Fundamental.Features;
using AlgoTrader.Fundamental.ML;
using AlgoTrader.MachineLearning;
using AlgoTrader.Technical.ML;

namespace AlgoTrader.Fundamental.Research;

public static class FundamentalStudyReplay
{
    public static async Task<int> VerifyAsync(string directory, string pricesPath, CancellationToken cancellationToken = default)
    {
        var json = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        json.Converters.Add(new JsonStringEnumConverter());
        using var plan = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(directory, "plan.json"), cancellationToken));
        var bytes = await File.ReadAllBytesAsync(pricesPath, cancellationToken);
        if (Convert.ToHexString(SHA256.HashData(bytes)) != plan.RootElement.GetProperty("MarketHash").GetString())
        {
            throw new InvalidDataException("Replay requires the exact retained qualified market bytes.");
        }
        var series = JsonSerializer.Deserialize<TechnicalMlSeries[]>(bytes, json)
            ?? throw new InvalidDataException("Market series are missing.");
        var observations = JsonSerializer.Deserialize<FundamentalStudyObservation[]>(await File.ReadAllTextAsync(Path.Combine(directory, "observations.json"), cancellationToken), json)
            ?? throw new InvalidDataException("Forecast evidence is missing.");
        var snapshots = JsonSerializer.Deserialize<FundamentalFeatureSnapshot[]>(await File.ReadAllTextAsync(Path.Combine(directory, "feature-snapshots.json"), cancellationToken), json)
            ?? throw new InvalidDataException("Feature snapshots are missing.");
        foreach (var snapshot in snapshots)
        {
            snapshot.Validate();
        }
        var features = snapshots.ToDictionary(row => row.Id);
        var checkedRows = 0;
        var maximumError = 0.0;
        foreach (var group in observations.GroupBy(row => (row.Horizon, row.Fold)))
        {
            var folder = Path.Combine(directory, group.Key.Horizon + "-" + group.Key.Fold);
            var technical = JsonSerializer.Deserialize<TechnicalTrendModel>(await File.ReadAllTextAsync(Path.Combine(folder, "technical.model.json"), cancellationToken), json)!;
            var fundamental = JsonSerializer.Deserialize<FundamentalModelArtifact>(await File.ReadAllTextAsync(Path.Combine(folder, "fundamental.model.json"), cancellationToken), json)!;
            var ensemble = JsonSerializer.Deserialize<EnsembleWeightSelection>(await File.ReadAllTextAsync(Path.Combine(folder, "ensemble.model.json"), cancellationToken), json)!;
            var symbols = group.Select(row => row.Symbol).ToHashSet(StringComparer.Ordinal);
            var prices = series.Where(item => symbols.Contains(item.Symbol)).SelectMany(item => TechnicalMlDataset.Build(item, technical.Protocol.ReturnProtocol))
                .ToDictionary(row => (row.Symbol, row.AsOf));
            var expected = group.ToArray();
            var rows = expected.Select(row => prices[(row.Symbol, row.DecisionAt)]).ToArray();
            var technicalPredictions = new TechnicalTrendPredictor().PredictVariants(technical, rows);
            var fundamentalPredictions = new FundamentalPredictor().PredictMany(fundamental, expected.Select(row => features[row.FeatureSnapshotId]).ToArray());
            for (var index = 0; index < expected.Length; index++)
            {
                var row = expected[index];
                if (row.Class != technical.Protocol.Classify(rows[index].ForwardReturn!.Value)
                    || row.LabelAvailableAt != rows[index].LabelEndAt || row.TechnicalModelId != technical.Id
                    || row.FundamentalModelId != fundamental.Id || row.TargetId != technical.Protocol.TargetId)
                {
                    throw new InvalidDataException("Replayed labels, models or targets differ from retained evidence.");
                }
                var signal = new MulticlassEngineSignal("Technical", technical.Id, row.Symbol, row.TargetId,
                    technical.Protocol.HorizonSessions, technical.Protocol.Currency, technical.Protocol.ClassNames.ToArray(),
                    row.DecisionAt, technical.CalibrationKnowledgeThrough, technicalPredictions[index].Selected);
                var combined = new EnsemblePredictor().Predict(ensemble, signal, fundamentalPredictions[index].Signal);
                foreach (var pair in new[]
                {
                    (row.TechnicalRaw, technicalPredictions[index].Raw), (row.Technical, technicalPredictions[index].Selected),
                    (row.FundamentalRaw, fundamentalPredictions[index].RawProbabilities), (row.Fundamental, fundamentalPredictions[index].Signal.Probabilities),
                    (row.Combined, combined.Probabilities)
                })
                {
                    var difference = pair.Item1.Zip(pair.Item2, (left, right) => Math.Abs(left - right)).Max();
                    maximumError = Math.Max(maximumError, difference);
                    if (pair.Item1.Length != pair.Item2.Length || difference > 1e-10)
                    {
                        throw new InvalidDataException("Native probability replay differs from retained forecasts.");
                    }
                }
                checkedRows++;
            }
        }
        await File.WriteAllTextAsync(Path.Combine(directory, "replay-verification.json"), JsonSerializer.Serialize(new
        {
            CheckedRows = checkedRows,
            MaximumProbabilityError = maximumError,
            Status = "VerifiedNativeReplay",
            PredictiveValidation = "NotEstablished"
        }, new JsonSerializerOptions { WriteIndented = true }), cancellationToken);
        return checkedRows;
    }
}
