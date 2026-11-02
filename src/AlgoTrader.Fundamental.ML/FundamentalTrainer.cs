using AlgoTrader.Fundamental.Features;
using AlgoTrader.MachineLearning;
using Microsoft.ML;
using Microsoft.ML.Data;
using Microsoft.ML.Trainers;
using Microsoft.ML.Transforms;

namespace AlgoTrader.Fundamental.ML;

public sealed class FundamentalTrainer : IFundamentalTrainer
{
    public FundamentalModelArtifact Train(FundamentalTrainingRow[] training, FundamentalTrainingRow[] calibration,
        FundamentalTrainingOptions options, DateTimeOffset calibrationStart, DateTimeOffset testStart)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        options = options with
        {
            ClassOrder = options.ClassOrder.ToArray()
        };
        ValidateRows(training, options);
        ValidateRows(calibration, options);
        var schema = training[0].Features;
        if (calibrationStart >= testStart
            || training.Any(row => row.Features.DecisionAt >= calibrationStart || row.LabelAvailableAt >= calibrationStart)
            || calibration.Any(row => row.Features.DecisionAt < calibrationStart || row.Features.DecisionAt >= testStart || row.LabelAvailableAt >= testStart)
            || training.Concat(calibration).Any(row => row.Features.Profile != schema.Profile
                || row.Features.KnowledgeMode != schema.KnowledgeMode || !row.Features.FeatureNames.SequenceEqual(schema.FeatureNames))
            || Enumerable.Range(0, options.ClassOrder.Length).Any(label => training.Count(row => row.Class == label) < options.MinimumClassSupport)
            || calibration.Length < options.MinimumCalibrationRows
            || calibration.Select(row => row.Features.DecisionAt).Distinct().Count() < options.MinimumCalibrationDates
            || calibration.Select(row => row.Class).Distinct().Count() < 2)
        {
            throw new ArgumentException("Independent purged partitions, compatible schemas and declared class/date support are required.");
        }
        var preprocessor = FundamentalPreprocessor.Fit(training.Select(row => row.Features).ToArray());
        var context = new MLContext(options.Seed);
        var definition = SchemaDefinition.Create(typeof(FundamentalMlInput));
        definition[nameof(FundamentalMlInput.Features)].ColumnType = new VectorDataViewType(NumberDataViewType.Single, schema.Values.Length * 3);
        FundamentalMlInput Input(FundamentalTrainingRow row) => new()
        {
            Features = preprocessor.Transform(row.Features),
            Label = (uint)row.Class
        };
        var data = context.Data.LoadFromEnumerable(training.Select(Input), definition);
        var estimator = context.Transforms.Conversion.MapValueToKey(nameof(FundamentalMlInput.Label),
                keyOrdinality: ValueToKeyMappingEstimator.KeyOrdinality.ByValue)
            .Append(context.MulticlassClassification.Trainers.SdcaMaximumEntropy(new SdcaMaximumEntropyMulticlassTrainer.Options
            {
                LabelColumnName = nameof(FundamentalMlInput.Label),
                FeatureColumnName = nameof(FundamentalMlInput.Features),
                MaximumNumberOfIterations = options.MaximumIterations,
                NumberOfThreads = 1,
                L1Regularization = 0,
                L2Regularization = (float)options.L2
            }));
        var pipeline = estimator.Fit(data);
        var calibrationData = context.Data.LoadFromEnumerable(calibration.Select(Input), definition);
        var scores = context.Data.CreateEnumerable<FundamentalMlOutput>(pipeline.Transform(calibrationData), false).Select(row => row.Score).ToArray();
        if (scores.Any(score => score.Length != options.ClassOrder.Length))
        {
            throw new InvalidDataException("Native class mapping differs from the declared ordered target.");
        }
        var temperature = FundamentalCalibration.Fit(scores, calibration.Select(row => row.Class).ToArray(), options.ProbabilityFloor);
        using var memory = new MemoryStream();
        context.Model.Save(pipeline, data.Schema, memory);
        var frequencies = Enumerable.Range(0, options.ClassOrder.Length)
            .Select(label => training.Count(row => row.Class == label) / (double)training.Length).ToArray();
        var model = new FundamentalModelArtifact(string.Empty, options, schema.Profile, schema.FeatureNames.ToArray(),
            schema.KnowledgeMode, preprocessor, memory.ToArray(), temperature, training.Max(row => row.LabelAvailableAt),
            calibration.Max(row => row.LabelAvailableAt), MlContentIdentity.Compute(new
            {
                training,
                calibration
            }),
            frequencies, training.Length, calibration.Length);
        return model with
        {
            Id = FundamentalModelArtifact.ComputeId(model)
        };
    }

    private static void ValidateRows(FundamentalTrainingRow[] rows, FundamentalTrainingOptions options)
    {
        if (rows is null || rows.Length == 0 || rows.Any(row => row is null || row.Features is null
            || row.Class < 0 || row.Class >= options.ClassOrder.Length || row.LabelAvailableAt <= row.Features.DecisionAt)
            || rows.GroupBy(row => (row.Features.Symbol, row.Features.DecisionAt)).Any(group => group.Count() > 1))
        {
            throw new ArgumentException("Unique, labelled and chronologically mature feature rows are required.");
        }
        foreach (var row in rows)
        {
            row.Features.Validate();
            if (!row.Features.HasQualifiedDebt())
            {
                throw new ArgumentException("Unqualified selected debt cannot enter training or calibration through imputation.");
            }
            if (row.Features.Values.Count(value => value.HasValue) < row.Features.Values.Length * options.MinimumCoverage)
            {
                throw new ArgumentException("Feature coverage is below the frozen policy.");
            }
        }
    }
}
