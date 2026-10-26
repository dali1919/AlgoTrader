using AlgoTrader.MachineLearning;
using Microsoft.ML.Trainers.LightGbm;
using Microsoft.ML.Transforms;
using Microsoft.ML;

namespace AlgoTrader.Macro.ML;

public sealed class MacroMlTrainer
{
    public MacroMlModel Train(MacroMlTrainingRow[] rows, MacroMlOptions options, DateTimeOffset testStart, string[] developmentSymbols)
    {
        options.Validate();
        if (rows is null || rows.Length == 0 || developmentSymbols is null || developmentSymbols.Length == 0
            || developmentSymbols.Any(string.IsNullOrWhiteSpace) || developmentSymbols.Distinct().Count() != developmentSymbols.Length
            || rows.Any(row => row is null || row.Features is null || !developmentSymbols.Contains(row.Features.Symbol)
                || row.LabelAvailableAt <= row.Features.DecisionAt || row.LabelAvailableAt >= testStart || row.Class < 0 || row.Class >= options.ClassOrder.Length)
            || rows.GroupBy(row => (row.Features.Symbol, row.Features.DecisionAt)).Any(group => group.Count() > 1))
        {
            throw new ArgumentException("Unique development-only rows with mature labels strictly before the test are required.");
        }
        foreach (var row in rows)
        {
            row.Features.Validate();
            if (row.Features.SchemaId != options.SchemaId)
            {
                throw new ArgumentException("Training snapshots must preserve the declared macro knowledge and feature schema.");
            }
        }
        var dates = rows.Select(row => row.Features.DecisionAt).Distinct().OrderBy(value => value).ToArray();
        var split = (int)Math.Floor(dates.Length * (1 - options.CalibrationFraction));
        if (split < 1 || split >= dates.Length)
        {
            throw new ArgumentException("Independent chronological macro partitions are required.");
        }
        var calibrationStart = options.CalibrationMonths.HasValue
            ? testStart.AddMonths(-options.CalibrationMonths.Value) : dates[split];
        var train = rows.Where(row => row.Features.DecisionAt < calibrationStart && row.LabelAvailableAt < calibrationStart)
            .OrderBy(row => row.Features.DecisionAt).ThenBy(row => row.Features.Symbol, StringComparer.Ordinal).ToArray();
        var calibration = rows.Where(row => row.Features.DecisionAt >= calibrationStart)
            .OrderBy(row => row.Features.DecisionAt).ThenBy(row => row.Features.Symbol, StringComparer.Ordinal).ToArray();
        var counts = Enumerable.Range(0, options.ClassOrder.Length).Select(label => train.Count(row => row.Class == label)).ToArray();
        var calibrationCounts = Enumerable.Range(0, options.ClassOrder.Length).Select(label => calibration.Count(row => row.Class == label)).ToArray();
        if (train.Select(row => row.Features.DecisionAt).Distinct().Count() < options.MinimumTrainingDates
            || calibration.Select(row => row.Features.DecisionAt).Distinct().Count() < options.MinimumCalibrationDates
            || counts.Any(count => count < options.MinimumClassSupport) || calibrationCounts.Count(count => count > 0) < 2
            || Enumerable.Range(0, 6).Any(i => train.Count(row => row.Features.Values[2 * i + 1] == 1) < options.MinimumClassSupport))
        {
            throw new ArgumentException("InsufficientPurgedMacroSupport");
        }
        var dateCounts = rows.GroupBy(row => row.Features.DecisionAt).ToDictionary(group => group.Key, group => group.Count());
        MacroMlNativeInput Input(MacroMlTrainingRow row) => new()
        {
            Features = row.Features.Values,
            Label = (uint)row.Class,
            Weight = 1f / dateCounts[row.Features.DecisionAt]
        };
        var context = new MLContext(options.Seed);
        var data = MacroMlNative.Data(context, train.Select(Input), 12);
        var pipeline = context.Transforms.Conversion.MapValueToKey(nameof(MacroMlNativeInput.Label), keyOrdinality: ValueToKeyMappingEstimator.KeyOrdinality.ByValue)
            .Append(context.MulticlassClassification.Trainers.LightGbm(new LightGbmMulticlassTrainer.Options
            {
                NumberOfIterations = options.NumberOfIterations,
                NumberOfLeaves = options.NumberOfLeaves,
                MinimumExampleCountPerLeaf = options.MinimumExampleCountPerLeaf,
                LearningRate = options.LearningRate,
                NumberOfThreads = 1,
                Seed = options.Seed,
                UseSoftmax = true,
                LabelColumnName = nameof(MacroMlNativeInput.Label),
                FeatureColumnName = nameof(MacroMlNativeInput.Features),
                ExampleWeightColumnName = nameof(MacroMlNativeInput.Weight)
            })).Fit(data);
        var scores = context.Data.CreateEnumerable<MacroMlNativeOutput>(pipeline.Transform(MacroMlNative.Data(context, calibration.Select(Input), 12)), false)
            .Select(row => row.Score).ToArray();
        var temperature = MacroMlCalibration.Fit(scores, calibration.Select(row => row.Class).ToArray(),
            calibration.Select(row => 1.0 / dateCounts[row.Features.DecisionAt]).ToArray(), 1e-12);
        using var stream = new MemoryStream();
        context.Model.Save(pipeline, data.Schema, stream);
        var model = new MacroMlModel(string.Empty, options, stream.ToArray(), temperature, train.Max(row => row.LabelAvailableAt), calibrationStart,
            calibration.Max(row => row.LabelAvailableAt), counts, calibrationCounts, developmentSymbols.OrderBy(value => value, StringComparer.Ordinal).ToArray(), MlContentIdentity.Compute(rows));
        return model with
        {
            Id = MacroMlModel.ComputeId(model)
        };
    }
}
