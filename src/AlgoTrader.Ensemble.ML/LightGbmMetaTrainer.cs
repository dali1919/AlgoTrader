using AlgoTrader.MachineLearning;
using Microsoft.ML.Trainers.LightGbm;
using Microsoft.ML.Transforms;
using Microsoft.ML;

namespace AlgoTrader.Ensemble.ML;

public sealed class LightGbmMetaTrainer
{
    public LightGbmMetaModel Train(LightGbmMetaRow[] rows, LightGbmMetaOptions options, DateTimeOffset outerTestStart,
        string[] developmentSymbols)
    {
        options.Validate();
        if (rows is null || rows.Length == 0 || developmentSymbols is null || developmentSymbols.Length == 0
            || developmentSymbols.Any(string.IsNullOrWhiteSpace) || developmentSymbols.Distinct().Count() != developmentSymbols.Length
            || rows.Any(row => row is null || row.Input is null || row.Input.Fundamental is null
                || !developmentSymbols.Contains(row.Input.Technical.Symbol) || row.LabelAvailableAt <= row.Input.Technical.DecisionAt
                || row.LabelAvailableAt >= outerTestStart || row.Class < 0 || row.Class >= (options.OutputTarget?.ClassOrder.Length ?? row.Input.Technical.ClassOrder.Length))
            || rows.GroupBy(row => (row.Input.Technical.Symbol, row.Input.Technical.DecisionAt)).Any(group => group.Count() > 1))
        {
            throw new ArgumentException("Unique mature OOF development observations strictly before the test are required.");
        }
        if (options.MacroTarget is not null && rows.Any(row => row.Input.Macro is null))
        {
            throw new ArgumentException("A configured third expert requires genuine OOF macro observations for every training row.");
        }
        var first = rows[0].Input.Technical;
        var outputTarget = options.OutputTarget ?? MetaTargetDefinition.From(first);
        var snapshots = rows.Select(row => LightGbmMetaFeatures.CreateSnapshot(row.Input, options, DateTimeOffset.UtcNow)).ToArray();
        if (rows.Any(row => row.Input.Technical.TargetId != first.TargetId || row.Input.Technical.Currency != first.Currency
            || row.Input.Technical.HorizonSessions != first.HorizonSessions || !row.Input.Technical.ClassOrder.SequenceEqual(first.ClassOrder)))
        {
            throw new ArgumentException("A meta-model cannot mix target, horizon, currency or ordered classes.");
        }
        var policy = options.PartitionOptions;
        var dates = rows.Select(row => row.Input.Technical.DecisionAt).Distinct().OrderBy(value => value).ToArray();
        var split = (int)Math.Floor(dates.Length * (1 - policy.CalibrationFraction));
        if (split <= 0 || split >= dates.Length)
        {
            throw new ArgumentException("Independent chronological meta partitions are required.");
        }
        var calibrationStart = policy.CalibrationMonths.HasValue
            ? outerTestStart.AddMonths(-policy.CalibrationMonths.Value) : dates[split];
        var train = Enumerable.Range(0, rows.Length).Where(i => rows[i].Input.Technical.DecisionAt < calibrationStart
            && rows[i].LabelAvailableAt < calibrationStart).OrderBy(i => rows[i].Input.Technical.DecisionAt).ThenBy(i => rows[i].Input.Technical.Symbol).ToArray();
        var calibration = Enumerable.Range(0, rows.Length).Where(i => rows[i].Input.Technical.DecisionAt >= calibrationStart)
            .OrderBy(i => rows[i].Input.Technical.DecisionAt).ThenBy(i => rows[i].Input.Technical.Symbol).ToArray();
        var counts = Enumerable.Range(0, outputTarget.ClassOrder.Length).Select(label => train.Count(i => rows[i].Class == label)).ToArray();
        var calibrationCounts = Enumerable.Range(0, outputTarget.ClassOrder.Length).Select(label => calibration.Count(i => rows[i].Class == label)).ToArray();
        if (counts.Any(count => count < policy.MinimumClassSupport)
            || train.Select(i => rows[i].Input.Technical.DecisionAt).Distinct().Count() < policy.MinimumTrainingDates
            || calibration.Length < policy.MinimumCalibrationRows
            || calibration.Select(i => rows[i].Input.Technical.DecisionAt).Distinct().Count() < policy.MinimumCalibrationDates
            || calibrationCounts.Count(count => count > 0) < 2)
        {
            throw new ArgumentException("InsufficientPurgedMetaTrainingOrCalibrationSupport");
        }
        var contextCounts = options.ContextFeatures.ToDictionary(definition => definition.Name,
            definition => train.Count(i => rows[i].Input.Context.Any(value => value.Name == definition.Name)));
        foreach (var definition in options.CategoryFeatures)
        {
            contextCounts.Add(definition.Name, train.Count(i => (rows[i].Input.Categories ?? []).Any(value => value.Name == definition.Name)));
        }
        if (contextCounts.Values.Any(count => count < policy.MinimumClassSupport))
        {
            throw new ArgumentException("Configured context lacks training observations; disable that feature or qualify its data.");
        }
        var dateCounts = rows.GroupBy(row => row.Input.Technical.DecisionAt).ToDictionary(group => group.Key, group => group.Count());
        LightGbmMetaNativeInput Input(int index) => new()
        {
            Features = LightGbmMetaFeatures.ApplyExpertMask(snapshots[index].Values, LightGbmMetaFeatures.Names(outputTarget.ClassOrder, options), options),
            Label = (uint)rows[index].Class,
            Weight = 1f / dateCounts[rows[index].Input.Technical.DecisionAt]
        };
        var context = new MLContext(policy.Seed);
        var width = snapshots[0].Values.Length;
        var data = LightGbmMetaNative.Data(context, train.Select(Input), width);
        var estimator = context.Transforms.Conversion.MapValueToKey(nameof(LightGbmMetaNativeInput.Label),
                keyOrdinality: ValueToKeyMappingEstimator.KeyOrdinality.ByValue)
            .Append(context.MulticlassClassification.Trainers.LightGbm(new LightGbmMulticlassTrainer.Options
            {
                LabelColumnName = nameof(LightGbmMetaNativeInput.Label),
                FeatureColumnName = nameof(LightGbmMetaNativeInput.Features),
                ExampleWeightColumnName = nameof(LightGbmMetaNativeInput.Weight),
                NumberOfIterations = options.NumberOfIterations,
                NumberOfLeaves = options.NumberOfLeaves,
                MinimumExampleCountPerLeaf = options.MinimumExampleCountPerLeaf,
                LearningRate = options.LearningRate,
                NumberOfThreads = 1,
                Seed = policy.Seed,
                UseSoftmax = true
            }));
        var pipeline = estimator.Fit(data);
        var scores = context.Data.CreateEnumerable<LearnedEnsembleOutput>(pipeline.Transform(
            LightGbmMetaNative.Data(context, calibration.Select(Input), width)), false).Select(row => row.Score).ToArray();
        var temperature = LearnedEnsembleCalibration.Fit(scores, calibration.Select(i => rows[i].Class).ToArray(),
            calibration.Select(i => 1.0 / dateCounts[rows[i].Input.Technical.DecisionAt]).ToArray(), policy.ProbabilityFloor);
        using var memory = new MemoryStream();
        context.Model.Save(pipeline, data.Schema, memory);
        var model = new LightGbmMetaModel(string.Empty, options, outputTarget.TargetId, outputTarget.HorizonSessions, outputTarget.Currency,
            outputTarget.ClassOrder.ToArray(), LightGbmMetaFeatures.Names(outputTarget.ClassOrder, options), memory.ToArray(), temperature,
            train.Max(i => rows[i].LabelAvailableAt), calibrationStart, calibration.Max(i => rows[i].LabelAvailableAt), counts,
            calibrationCounts, developmentSymbols.OrderBy(symbol => symbol).ToArray(),
            train.Select(i => rows[i].Input.AssetClass).Distinct().OrderBy(value => value).ToArray(), contextCounts, MlContentIdentity.Compute(rows));
        return model with
        {
            Id = LightGbmMetaModel.ComputeId(model)
        };
    }
}
