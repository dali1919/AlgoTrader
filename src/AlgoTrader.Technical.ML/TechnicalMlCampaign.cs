using System.Text.Json;

namespace AlgoTrader.Technical.ML;

public static class TechnicalMlCampaign
{
    public static Task RunAsync(TechnicalMlCampaignRequest request, string outputDirectory,
        CancellationToken cancellationToken = default) => RunCoreAsync(request, outputDirectory, null, cancellationToken);

    internal static Task RunWithStoredFeaturesAsync(TechnicalMlCampaignRequest request, string outputDirectory,
        IReadOnlyDictionary<string, TechnicalFeatureFrame[]> storedFeatures, CancellationToken cancellationToken) =>
        RunCoreAsync(request, outputDirectory, storedFeatures, cancellationToken);

    private static async Task RunCoreAsync(TechnicalMlCampaignRequest request, string outputDirectory,
        IReadOnlyDictionary<string, TechnicalFeatureFrame[]>? storedFeatures, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Directory.Exists(outputDirectory) || request.Series.Length == 0 || request.Folds.Length == 0
            || request.Series.Select(series => series.Symbol).Distinct(StringComparer.Ordinal).Count() != request.Series.Length
            || request.Folds.Select(fold => fold.Id).Distinct(StringComparer.Ordinal).Count() != request.Folds.Length
            || request.Folds.Any(fold => string.IsNullOrWhiteSpace(fold.Id) || fold.Id.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-'))
            || request.Folds.OrderBy(fold => fold.TestStart).Zip(request.Folds.OrderBy(fold => fold.TestStart).Skip(1))
                .Any(pair => pair.First.TestEnd > pair.Second.TestStart))
        {
            throw new ArgumentException("A new directory, unique assets, safe fold identifiers and nonoverlapping test windows are required.");
        }
        // Archive the complete declared request before fitting; this is retrospective development, not registration.
        Directory.CreateDirectory(outputDirectory);
        var json = new JsonSerializerOptions { WriteIndented = true };
        await File.WriteAllTextAsync(Path.Combine(outputDirectory, "request.json"), JsonSerializer.Serialize(request, json), cancellationToken);
        var rows = request.Series.SelectMany(series => storedFeatures is null
            ? TechnicalMlDataset.Build(series, request.Protocol, request.Benchmark)
            : TechnicalMlDataset.BuildWithFeatures(series, request.Protocol, storedFeatures[series.Symbol], request.Benchmark)).ToArray();
        var results = new List<TechnicalMlEvaluation>();
        foreach (var fold in request.Folds.OrderBy(fold => fold.TestStart))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var split = TechnicalMlSplit.Create(rows, fold.CalibrationStart, fold.TestStart, fold.TestEnd, request.EvaluationCutoff);
            foreach (var algorithm in Enum.GetValues<TechnicalMlAlgorithm>())
            {
                var model = new TechnicalMlTrainer().Train(split, request.Protocol, algorithm, request.DatasetVersion);
                var file = Path.Combine(outputDirectory, fold.Id + "-" + algorithm + ".model.json");
                await File.WriteAllTextAsync(file, JsonSerializer.Serialize(model, json), cancellationToken);
                // Reopen the exact issued artifact for evaluation, including the separately fitted calibrator.
                var restored = JsonSerializer.Deserialize<TechnicalMlModel>(await File.ReadAllTextAsync(file, cancellationToken))
                    ?? throw new InvalidDataException("The saved model cannot be restored.");
                results.Add(TechnicalMlEvaluation.Evaluate(restored, split.Test, new TechnicalMlPredictor(), fold.Id));
            }
        }
        await File.WriteAllTextAsync(Path.Combine(outputDirectory, "report.json"), JsonSerializer.Serialize(new
        {
            Target = request.Protocol.TargetId,
            request.Protocol,
            PredictiveValidation = "NotEstablished",
            TemporalMode = "RetrospectiveReconstructionNotProspectivelyRegistered",
            PriceConvention = "SplitAdjustedOHLCNoDividends",
            FeatureSchema = TechnicalFeatureBuilder.SchemaId,
            VolumePolicy = "QualifiedOnlyWithExplicitAvailabilityMask",
            Results = results
        }, json), cancellationToken);
    }
}
