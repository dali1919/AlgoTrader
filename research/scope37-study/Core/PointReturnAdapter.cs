using AlgoTrader.MachineLearning;
using Microsoft.ML;
using Microsoft.ML.Data;
using Microsoft.ML.Trainers.LightGbm;

namespace ScopeStudy;

public static class PointReturnAdapter
{
    public static PointReturnModel Train(PreparedRow[] rows, DateTimeOffset cutoff)
    {
        RequireFitting(rows, cutoff);
        var transform = CompleteCorporateTransform.Fit(rows);
        var context = new MLContext(1919);
        var data = context.Data.LoadFromEnumerable(rows.Select(row => Input(row, transform)), Definition(transform.Lower.Length));
        var estimator = context.Regression.Trainers.LightGbm(new LightGbmRegressionTrainer.Options
        {
            LabelColumnName = nameof(PointReturnInput.Label), FeatureColumnName = nameof(PointReturnInput.Features),
            NumberOfIterations = 80, NumberOfLeaves = 7, MinimumExampleCountPerLeaf = 10,
            LearningRate = .05, NumberOfThreads = 1, Seed = 1919
        });
        var pipeline = estimator.Fit(data);
        using var stream = new MemoryStream();
        context.Model.Save(pipeline, data.Schema, stream);
        var model = new PointReturnModel(string.Empty, stream.ToArray(), transform, StudyTarget.Resolve("MediumRelativeSPY").ReturnProtocol.TargetId,
            rows.Max(row => row.LabelEndAt!.Value), MlContentIdentity.Compute(rows));
        return model with { Id = PointReturnModel.ComputeId(model) };
    }

    public static double[] Predict(PointReturnModel model, PreparedRow[] rows)
    {
        StudyAdmission.Validate(rows);
        if (model.Id != PointReturnModel.ComputeId(model) || model.TargetId != StudyTarget.Resolve("MediumRelativeSPY").ReturnProtocol.TargetId
            || rows.Any(row => row.AsOf <= model.TrainingKnowledgeThrough))
        {
            throw new ArgumentException("An intact relative-return model and strictly later observations are required.");
        }
        var context = new MLContext(1919);
        using var stream = new MemoryStream(model.Pipeline, false);
        var pipeline = context.Model.Load(stream, out _);
        var data = context.Data.LoadFromEnumerable(rows.Select(row => Input(row, model.Transform)), Definition(model.Transform.Lower.Length));
        var scores = context.Data.CreateEnumerable<PointReturnOutput>(pipeline.Transform(data), false).Select(row => (double)row.Score).ToArray();
        if (scores.Any(value => !double.IsFinite(value)))
        {
            throw new InvalidDataException("Finite continuous point-return predictions are required.");
        }
        return scores;
    }

    public static void RequireFitting(PreparedRow[] rows, DateTimeOffset cutoff)
    {
        StudyAdmission.Validate(rows);
        StudyTarget.ValidateRows(StudyTarget.Resolve("MediumRelativeSPY"), rows);
        if (rows.Length < 50 || rows.Any(row => !row.ForwardReturn.HasValue || !row.LabelEndAt.HasValue
            || row.AsOf >= cutoff || row.LabelEndAt >= cutoff || !float.IsFinite((float)row.ForwardReturn.Value)))
        {
            throw new ArgumentException("Observed finite relative outcomes strictly mature before fitting cutoff are required.");
        }
    }

    private static PointReturnInput Input(PreparedRow row, CompleteCorporateTransform transform) => new()
    {
        Label = (float)(row.ForwardReturn ?? 0), Features = row.Technical.Concat(transform.Apply(row.Fundamental)).ToArray()
    };

    private static SchemaDefinition Definition(int corporateWidth)
    {
        var definition = SchemaDefinition.Create(typeof(PointReturnInput));
        definition[nameof(PointReturnInput.Features)].ColumnType = new VectorDataViewType(NumberDataViewType.Single, 50 + corporateWidth);
        return definition;
    }
}
