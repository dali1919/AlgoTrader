using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.ML;
using Microsoft.ML.Trainers.LightGbm;

namespace AlgoTrader.Technical.ML;

public sealed class TechnicalMlTrainer
{
    public TechnicalMlModel Train(TechnicalMlSplit split, TechnicalMlProtocol protocol,
        TechnicalMlAlgorithm algorithm, string datasetVersion)
    {
        ArgumentNullException.ThrowIfNull(split);
        ArgumentNullException.ThrowIfNull(protocol);
        protocol.Validate();
        ValidatePartition(split.Train, protocol);
        ValidatePartition(split.Calibration, protocol);
        if (!Enum.IsDefined(algorithm) || string.IsNullOrWhiteSpace(datasetVersion)
            || split.Train.Any(row => row.AsOf >= split.CalibrationStart || row.LabelEndAt >= split.CalibrationStart)
            || split.Calibration.Any(row => row.AsOf < split.CalibrationStart || row.AsOf >= split.TestStart || row.LabelEndAt >= split.TestStart)
            || split.CalibrationStart >= split.TestStart)
        {
            throw new ArgumentException("Training and independent calibration must be temporally purged before test.");
        }
        var context = new MLContext(seed: protocol.Seed);
        var training = context.Data.LoadFromEnumerable(split.Train.Select(ToInput));
        IEstimator<ITransformer> estimator = algorithm == TechnicalMlAlgorithm.LightGbm
            ? context.BinaryClassification.Trainers.LightGbm(new LightGbmBinaryTrainer.Options
            {
                LabelColumnName = nameof(TechnicalMlInput.Label),
                FeatureColumnName = nameof(TechnicalMlInput.Features),
                NumberOfIterations = 80,
                NumberOfLeaves = 7,
                MinimumExampleCountPerLeaf = 20,
                LearningRate = 0.05,
                NumberOfThreads = 1,
                Seed = protocol.Seed
            })
            : context.Transforms.NormalizeMeanVariance(nameof(TechnicalMlInput.Features))
                .Append(context.BinaryClassification.Trainers.SdcaLogisticRegression(
                    labelColumnName: nameof(TechnicalMlInput.Label), featureColumnName: nameof(TechnicalMlInput.Features),
                    maximumNumberOfIterations: 100));
        var pipeline = estimator.Fit(training);
        var calibration = context.Data.LoadFromEnumerable(split.Calibration.Select(ToInput));
        var scores = context.Data.CreateEnumerable<TechnicalMlOutput>(pipeline.Transform(calibration), reuseRowObject: false)
            .Select(output => (double)output.Score).ToArray();
        var (slope, intercept, diagnostics) = FitCalibration(scores, split.Calibration.Select(row => row.Label == true).ToArray());
        using var memory = new MemoryStream();
        context.Model.Save(pipeline, training.Schema, memory);
        var bytes = memory.ToArray();
        var datasetHash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            DatasetVersion = datasetVersion,
            Protocol = protocol,
            Train = split.Train,
            Calibration = split.Calibration
        })));
        var model = new TechnicalMlModel(string.Empty, algorithm, protocol, TechnicalMlDataset.FeatureNames.ToArray(), datasetHash,
            "SplitAdjustedOHLCNoDividends", bytes, slope, intercept,
            split.Train.Max(row => row.LabelEndAt!.Value), split.Calibration.Max(row => row.LabelEndAt!.Value),
            split.Train.Average(row => row.Label == true ? 1.0 : 0.0), split.Train.Length, split.Calibration.Length, diagnostics);
        return model with
        {
            Id = TechnicalMlIntegrity.Compute(model)
        };
    }

    private static TechnicalMlInput ToInput(TechnicalMlRow row) => new() { Features = row.Features, Label = row.Label == true };

    private static void ValidatePartition(TechnicalMlRow[] rows, TechnicalMlProtocol protocol)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Any(row => row is null || row.Features is null || string.IsNullOrWhiteSpace(row.Symbol)))
        {
            throw new ArgumentException("Fitting rows and feature vectors are required.");
        }
        if (rows.Length < 40 || rows.Select(row => row.Label).Distinct().Count() != 2
            || rows.Any(row => row.Label is null || row.LabelEndAt is null || row.LabelEndAt <= row.AsOf
                || row.ForwardReturn is null || !double.IsFinite(row.ForwardReturn.Value)
                || row.Label != row.ForwardReturn.Value > protocol.TargetReturn
                || row.Features.Length != TechnicalMlDataset.FeatureCount || row.Features.Any(value => !float.IsFinite(value)))
            || rows.GroupBy(row => (row.Symbol, row.AsOf)).Any(group => group.Count() != 1))
        {
            throw new ArgumentException("Each fitting partition requires at least 40 unique finite mature rows and both target classes.");
        }
    }

    private static (double Slope, double Intercept, TechnicalMlCalibrationDiagnostics Diagnostics) FitCalibration(double[] scores, bool[] labels)
    {
        if (scores.Any(value => !double.IsFinite(value)))
        {
            throw new ArgumentException("Finite calibration margins are required.");
        }
        var mean = scores.Average();
        var scale = Math.Sqrt(scores.Average(value => Math.Pow(value - mean, 2)));
        scale = scale < 1e-10 ? 1 : scale;
        var prevalence = labels.Average(value => value ? 1.0 : 0.0);
        var intercept = Math.Log(prevalence / (1 - prevalence));
        var slope = 0.0;
        var gradientNorm = double.PositiveInfinity;
        var epochs = 0;
        for (var epoch = 0; epoch < 10000; epoch++)
        {
            var interceptGradient = 0.0;
            var slopeGradient = 0.0;
            for (var i = 0; i < scores.Length; i++)
            {
                var normalized = (scores[i] - mean) / scale;
                var residual = TechnicalMlPredictor.Sigmoid(intercept + slope * normalized) - (labels[i] ? 1 : 0);
                interceptGradient += residual;
                slopeGradient += residual * normalized;
            }
            interceptGradient /= scores.Length;
            slopeGradient = slopeGradient / scores.Length + 0.01 * slope;
            gradientNorm = Math.Sqrt(interceptGradient * interceptGradient + slopeGradient * slopeGradient);
            epochs = epoch + 1;
            if (gradientNorm < 1e-5)
            {
                break;
            }
            intercept -= 0.1 * interceptGradient;
            slope -= 0.1 * slopeGradient;
        }
        if (!double.IsFinite(gradientNorm) || gradientNorm >= 1e-5)
        {
            throw new InvalidOperationException("Independent calibration did not converge; no model is issued.");
        }
        return (slope / scale, intercept - slope * mean / scale, new(epochs, gradientNorm, true));
    }
}
