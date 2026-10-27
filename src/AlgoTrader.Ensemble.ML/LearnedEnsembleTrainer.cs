using AlgoTrader.MachineLearning;
using Microsoft.ML;
using Microsoft.ML.Data;
using Microsoft.ML.Trainers;
using Microsoft.ML.Transforms;

namespace AlgoTrader.Ensemble.ML;

public sealed class LearnedEnsembleTrainer
{
    public LearnedEnsembleModel Train(EnsembleValidationRow[] rows, LearnedEnsembleOptions options,
        DateTimeOffset outerTestStart, string[] developmentSymbols)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        if (rows is null || rows.Length == 0 || rows.Any(row => row is null || row.Technical is null || row.Fundamental is null)
            || developmentSymbols is null || developmentSymbols.Length == 0 || developmentSymbols.Any(string.IsNullOrWhiteSpace)
            || developmentSymbols.Distinct(StringComparer.Ordinal).Count() != developmentSymbols.Length
            || rows.Any(row => !developmentSymbols.Contains(row.Technical.Symbol, StringComparer.Ordinal)
                || row.LabelAvailableAt <= row.Technical.DecisionAt || row.LabelAvailableAt >= outerTestStart
                || row.Class < 0 || row.Class >= row.Technical.ClassOrder.Length)
            || rows.GroupBy(row => (row.Technical.Symbol, row.Technical.DecisionAt)).Any(group => group.Count() > 1))
        {
            throw new ArgumentException("Unique mature OOF development rows strictly before the outer test are required.");
        }
        var first = rows[0].Technical;
        foreach (var row in rows)
        {
            LearnedEnsembleFeatures.Build(row.Technical, row.Fundamental, options.ProbabilityFloor);
            if (row.Technical.TargetId != first.TargetId || row.Technical.HorizonSessions != first.HorizonSessions
                || row.Technical.Currency != first.Currency || !row.Technical.ClassOrder.SequenceEqual(first.ClassOrder))
            {
                throw new ArgumentException("A learned ensemble cannot mix ordered targets.");
            }
        }
        var dates = rows.Select(row => row.Technical.DecisionAt).Distinct().OrderBy(date => date).ToArray();
        var split = (int)Math.Floor(dates.Length * (1 - options.CalibrationFraction));
        if (split <= 0 || split >= dates.Length)
        {
            throw new ArgumentException("Independent chronological meta-training and calibration are required.");
        }
        var calibrationStart = options.CalibrationMonths.HasValue
            ? outerTestStart.AddMonths(-options.CalibrationMonths.Value) : dates[split];
        var training = rows.Where(row => row.Technical.DecisionAt < calibrationStart && row.LabelAvailableAt < calibrationStart)
            .OrderBy(row => row.Technical.DecisionAt).ThenBy(row => row.Technical.Symbol, StringComparer.Ordinal).ToArray();
        var calibration = rows.Where(row => row.Technical.DecisionAt >= calibrationStart)
            .OrderBy(row => row.Technical.DecisionAt).ThenBy(row => row.Technical.Symbol, StringComparer.Ordinal).ToArray();
        var classes = first.ClassOrder.Length;
        var trainingCounts = Enumerable.Range(0, classes).Select(label => training.Count(row => row.Class == label)).ToArray();
        var calibrationCounts = Enumerable.Range(0, classes).Select(label => calibration.Count(row => row.Class == label)).ToArray();
        if (trainingCounts.Any(count => count < options.MinimumClassSupport)
            || training.Select(row => row.Technical.DecisionAt).Distinct().Count() < options.MinimumTrainingDates
            || calibration.Length < options.MinimumCalibrationRows
            || calibration.Select(row => row.Technical.DecisionAt).Distinct().Count() < options.MinimumCalibrationDates
            || calibrationCounts.Count(count => count > 0) < 2)
        {
            throw new ArgumentException("InsufficientPurgedMetaTrainingOrCalibrationSupport");
        }
        var context = new MLContext(options.Seed);
        var schema = SchemaDefinition.Create(typeof(LearnedEnsembleInput));
        schema[nameof(LearnedEnsembleInput.Features)].ColumnType = new VectorDataViewType(NumberDataViewType.Single, 2 * (classes - 1));
        var dateCounts = rows.GroupBy(row => row.Technical.DecisionAt).ToDictionary(group => group.Key, group => group.Count());
        LearnedEnsembleInput Input(EnsembleValidationRow row) => new()
        {
            Features = LearnedEnsembleFeatures.Build(row.Technical, row.Fundamental, options.ProbabilityFloor),
            Label = (uint)row.Class,
            Weight = 1f / dateCounts[row.Technical.DecisionAt]
        };
        var data = context.Data.LoadFromEnumerable(training.Select(Input), schema);
        var estimator = context.Transforms.Conversion.MapValueToKey(nameof(LearnedEnsembleInput.Label),
                keyOrdinality: ValueToKeyMappingEstimator.KeyOrdinality.ByValue)
            .Append(context.Transforms.NormalizeMeanVariance(nameof(LearnedEnsembleInput.Features)))
            .Append(context.MulticlassClassification.Trainers.SdcaMaximumEntropy(new SdcaMaximumEntropyMulticlassTrainer.Options
            {
                LabelColumnName = nameof(LearnedEnsembleInput.Label),
                FeatureColumnName = nameof(LearnedEnsembleInput.Features),
                ExampleWeightColumnName = nameof(LearnedEnsembleInput.Weight),
                NumberOfThreads = 1,
                MaximumNumberOfIterations = options.MaximumIterations,
                L1Regularization = 0,
                L2Regularization = (float)options.L2
            }));
        var pipeline = estimator.Fit(data);
        var calibratedData = context.Data.LoadFromEnumerable(calibration.Select(Input), schema);
        var scores = context.Data.CreateEnumerable<LearnedEnsembleOutput>(pipeline.Transform(calibratedData), false).Select(row => row.Score).ToArray();
        if (scores.Any(score => score.Length != classes))
        {
            throw new InvalidDataException("Native meta-model class mapping differs from the ordered target.");
        }
        var inverseTemperature = LearnedEnsembleCalibration.Fit(scores, calibration.Select(row => row.Class).ToArray(),
            calibration.Select(row => 1.0 / dateCounts[row.Technical.DecisionAt]).ToArray(), options.ProbabilityFloor);
        VBuffer<float>[] weights = [];
        pipeline.LastTransformer.Model.GetWeights(ref weights, out var classCount);
        var coefficients = weights.Take(classCount).Select(buffer => buffer.DenseValues().ToArray()).ToArray();
        var biases = pipeline.LastTransformer.Model.GetBiases().ToArray();
        using var memory = new MemoryStream();
        context.Model.Save(pipeline, data.Schema, memory);
        var result = new LearnedEnsembleModel(string.Empty, options, first.TargetId, first.HorizonSessions, first.Currency,
            first.ClassOrder.ToArray(), LearnedEnsembleFeatures.Names(first.ClassOrder), memory.ToArray(), coefficients, biases,
            inverseTemperature, training.Max(row => row.LabelAvailableAt), calibrationStart, calibration.Max(row => row.LabelAvailableAt),
            training.Length, calibration.Length, rows.Length - training.Length - calibration.Length, trainingCounts, calibrationCounts,
            developmentSymbols.OrderBy(symbol => symbol, StringComparer.Ordinal).ToArray(), MlContentIdentity.Compute(rows));
        return result with
        {
            Id = LearnedEnsembleModel.ComputeId(result)
        };
    }
}
