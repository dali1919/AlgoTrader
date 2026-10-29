using AlgoTrader.MachineLearning;
using AlgoTrader.Technical.ML;
using Microsoft.ML;
using Microsoft.ML.Data;
using Microsoft.ML.Trainers.LightGbm;
using Microsoft.ML.Transforms;

namespace NativeFundamental;

public static class LightGbmAdapter
{
    public static AugmentedModel Train(AugmentedRow[] training, AugmentedRow[] calibration, DateTimeOffset calibrationStart,
        DateTimeOffset testStart, string variant, string[] featureNames, TechnicalTrendProtocol? target = null)
    {
        target?.Validate();
        ValidateRows(training, featureNames.Length);
        ValidateRows(calibration, featureNames.Length);
        if (calibrationStart >= testStart || training.Any(row => row.AsOf >= calibrationStart || row.LabelEndAt >= calibrationStart)
            || calibration.Any(row => row.AsOf < calibrationStart || row.AsOf >= testStart || row.LabelEndAt >= testStart))
        {
            throw new ArgumentException("Strictly purged independent fitting/calibration partitions are required.");
        }
        var context = new MLContext(1919);
        var definition = Definition(featureNames.Length);
        var data = context.Data.LoadFromEnumerable(training.Select(Input), definition);
        var settings = new TechnicalTrendTrainingOptions();
        var estimator = context.Transforms.Conversion.MapValueToKey(nameof(VectorInput.Label), keyOrdinality: ValueToKeyMappingEstimator.KeyOrdinality.ByValue)
            .Append(context.MulticlassClassification.Trainers.LightGbm(new LightGbmMulticlassTrainer.Options
            {
                LabelColumnName = nameof(VectorInput.Label), FeatureColumnName = nameof(VectorInput.Features),
                NumberOfIterations = settings.LightGbmIterations, NumberOfLeaves = settings.NumberOfLeaves,
                MinimumExampleCountPerLeaf = settings.MinimumExampleCountPerLeaf, LearningRate = settings.LearningRate,
                NumberOfThreads = settings.NumberOfThreads, Seed = 1919, UseSoftmax = true
            }));
        var pipeline = estimator.Fit(data);
        var scores = context.Data.CreateEnumerable<VectorOutput>(pipeline.Transform(context.Data.LoadFromEnumerable(calibration.Select(Input), definition)), false)
            .Select(row => row.Score).ToArray();
        var temperature = TemperatureCalibration.Fit(scores, calibration.Select(row => row.Class).ToArray());
        using var stream = new MemoryStream();
        context.Model.Save(pipeline, data.Schema, stream);
        var model = new AugmentedModel(string.Empty, variant, featureNames, stream.ToArray(), temperature,
            training.Max(row => row.LabelEndAt), calibration.Max(row => row.LabelEndAt), MlContentIdentity.Compute(training), MlContentIdentity.Compute(calibration), target?.TargetId, target?.HorizonSessions ?? 0);
        return model with { Id = AugmentedModel.ComputeId(model) };
    }

    public static double[][] Predict(AugmentedModel model, AugmentedRow[] rows, TechnicalTrendProtocol? expectedTarget = null)
    {
        CorporateHorizon.RequireTarget(model, expectedTarget);
        if (model.Id != AugmentedModel.ComputeId(model) || rows.Any(row => row.AsOf <= model.CalibrationKnowledgeThrough
            || row.Features.Length != model.FeatureNames.Length || row.Features.Any(value => !float.IsFinite(value))))
        {
            throw new ArgumentException("Intact frozen models and strictly later compatible rows are required.");
        }
        var context = new MLContext(1919);
        using var stream = new MemoryStream(model.Pipeline, false);
        var pipeline = context.Model.Load(stream, out _);
        var data = context.Data.LoadFromEnumerable(rows.Select(Input), Definition(model.FeatureNames.Length));
        return context.Data.CreateEnumerable<VectorOutput>(pipeline.Transform(data), false)
            .Select(row => TemperatureCalibration.Apply(row.Score, model.InverseTemperature)).ToArray();
    }

    private static VectorInput Input(AugmentedRow row) => new() { Features = row.Features, Label = (uint)row.Class };

    private static SchemaDefinition Definition(int count)
    {
        var definition = SchemaDefinition.Create(typeof(VectorInput));
        definition[nameof(VectorInput.Features)].ColumnType = new VectorDataViewType(NumberDataViewType.Single, count);
        return definition;
    }

    private static void ValidateRows(AugmentedRow[] rows, int featureCount)
    {
        if (rows.Length < 50 || featureCount < 1 || rows.Any(row => string.IsNullOrWhiteSpace(row.Symbol) || row.Class is < 0 or > 4
            || row.LabelEndAt <= row.AsOf || row.Features.Length != featureCount || row.Features.Any(value => !float.IsFinite(value)))
            || rows.GroupBy(row => (row.Symbol, row.AsOf)).Any(group => group.Count() != 1)
            || Enumerable.Range(0, 5).Any(label => rows.Count(row => row.Class == label) < 10))
        {
            throw new ArgumentException("Unique finite rows with native minimum class support are required.");
        }
    }
}
