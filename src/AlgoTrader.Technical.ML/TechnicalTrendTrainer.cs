using AlgoTrader.MachineLearning;
using Microsoft.ML;
using Microsoft.ML.Trainers;
using Microsoft.ML.Trainers.LightGbm;
using Microsoft.ML.Transforms;

namespace AlgoTrader.Technical.ML;

public sealed class TechnicalTrendTrainer
{
    public TechnicalTrendModel Train(TechnicalMlSplit split, TechnicalTrendProtocol protocol,
        TechnicalMlAlgorithm algorithm, string datasetVersion)
    {
        ArgumentNullException.ThrowIfNull(split);
        ArgumentNullException.ThrowIfNull(protocol);
        protocol.Validate();
        protocol = protocol.Freeze();
        ValidatePartition(split.Train, protocol);
        ValidatePartition(split.Calibration, protocol, false);
        if (!Enum.IsDefined(algorithm) || string.IsNullOrWhiteSpace(datasetVersion)
            || split.CalibrationStart >= split.TestStart
            || split.Train.Any(row => row.AsOf >= split.CalibrationStart || row.LabelEndAt >= split.CalibrationStart)
            || split.Calibration.Any(row => row.AsOf < split.CalibrationStart || row.AsOf >= split.TestStart || row.LabelEndAt >= split.TestStart))
        {
            throw new ArgumentException("Training and independent calibration must be strictly purged before test.");
        }
        var settings = protocol.TrainingOptions;
        byte[] bytes;
        float[][] scores;
        if (settings.Stability is not null)
        {
            if (algorithm != TechnicalMlAlgorithm.LogisticRegression)
            {
                throw new ArgumentException("Controlled training requires the softmax logistic algorithm.");
            }
            var controlled = ControlledSoftmaxTrainer.Train(split.Train.Select(row => protocol.SelectFeatures(row.Features)).ToArray(),
                split.Train.Select(row => protocol.ClassifyValidated(row.ForwardReturn!.Value)).ToArray(), protocol.ClassNames.Count, protocol.Seed, settings.Stability);
            bytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(controlled);
            scores = split.Calibration.Select(row => controlled.Predict(protocol.SelectFeatures(row.Features)).Select(value => (float)value).ToArray()).ToArray();
        }
        else
        {
            (bytes, scores, _) = FitLegacy(split, protocol, algorithm);
        }
        var frequencies = Frequencies(split.Train, protocol);
        var assetFrequencies = split.Train.GroupBy(row => row.Symbol).OrderBy(group => group.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => Frequencies(group.ToArray(), protocol));
        var selection = protocol.Selection?.Enabled == true
            ? TechnicalTrendSelection.Select(split.Calibration, scores, protocol, frequencies, assetFrequencies) : null;
        var inverseTemperature = selection?.InverseTemperature ?? (protocol.CalibrationOptions.Enabled
            ? TechnicalTrendCalibration.Fit(scores, split.Calibration.Select(row => protocol.ClassifyValidated(row.ForwardReturn!.Value)).ToArray(), protocol.CalibrationOptions) : 1);
        var model = new TechnicalTrendModel(string.Empty, protocol, algorithm,
            MlContentIdentity.Compute(new
            {
                datasetVersion,
                protocol,
                split.Train,
                split.Calibration
            }),
            TechnicalMlDataset.FeatureNames.ToArray(), bytes, inverseTemperature,
            split.Train.Max(row => row.LabelEndAt!.Value), split.Calibration.Max(row => row.LabelEndAt!.Value),
            frequencies, assetFrequencies, split.Train.Length, split.Calibration.Length, selection);
        return model with
        {
            Id = TechnicalTrendModel.ComputeId(model)
        };
    }

    internal static (byte[] Pipeline, float[][] Scores, float[][] TrainingScores) FitRawLogistic(TechnicalMlSplit split, TechnicalTrendProtocol protocol)
    {
        protocol.Validate();
        if (protocol.TrainingOptions.Stability is not null)
        {
            throw new ArgumentException("Raw logistic research fitting requires the native SDCA optimizer.");
        }
        ValidatePartition(split.Train, protocol);
        ValidatePartition(split.Calibration, protocol, false);
        if (split.CalibrationStart >= split.TestStart
            || split.Train.Any(row => row.AsOf >= split.CalibrationStart || row.LabelEndAt >= split.CalibrationStart)
            || split.Calibration.Any(row => row.AsOf < split.CalibrationStart || row.AsOf >= split.TestStart || row.LabelEndAt >= split.TestStart))
        {
            throw new ArgumentException("Raw logistic research fitting requires purged independent validation.");
        }
        return FitLegacy(split, protocol.Freeze(), TechnicalMlAlgorithm.LogisticRegression);
    }

    private static (byte[] Pipeline, float[][] Scores, float[][] TrainingScores) FitLegacy(TechnicalMlSplit split, TechnicalTrendProtocol protocol, TechnicalMlAlgorithm algorithm)
    {
        var context = new MLContext(seed: protocol.Seed);
        var mask = TechnicalMlDataset.FeatureNames.Select(name => protocol.SelectedFeatures.Contains(name, StringComparer.Ordinal)).ToArray();
        TechnicalTrendInput Input(TechnicalMlRow row) => new()
        {
            Features = row.Features.Select((value, index) => mask[index] ? value : 0f).ToArray(),
            Label = (uint)protocol.ClassifyValidated(row.ForwardReturn!.Value)
        };
        var training = context.Data.LoadFromEnumerable(split.Train.Select(Input));
        var settings = protocol.TrainingOptions;
        IEstimator<ITransformer> classifier = algorithm == TechnicalMlAlgorithm.LightGbm
            ? context.MulticlassClassification.Trainers.LightGbm(new LightGbmMulticlassTrainer.Options
            {
                LabelColumnName = nameof(TechnicalTrendInput.Label),
                FeatureColumnName = nameof(TechnicalTrendInput.Features),
                NumberOfIterations = settings.LightGbmIterations,
                NumberOfLeaves = settings.NumberOfLeaves,
                MinimumExampleCountPerLeaf = settings.MinimumExampleCountPerLeaf,
                LearningRate = settings.LearningRate,
                NumberOfThreads = settings.NumberOfThreads,
                Seed = protocol.Seed,
                UseSoftmax = true
            })
            : context.Transforms.NormalizeMeanVariance(nameof(TechnicalTrendInput.Features))
                .Append(context.MulticlassClassification.Trainers.SdcaMaximumEntropy(new SdcaMaximumEntropyMulticlassTrainer.Options
                {
                    LabelColumnName = nameof(TechnicalTrendInput.Label),
                    FeatureColumnName = nameof(TechnicalTrendInput.Features),
                    MaximumNumberOfIterations = settings.LogisticIterations,
                    NumberOfThreads = settings.NumberOfThreads,
                    L1Regularization = settings.LogisticL1Regularization,
                    L2Regularization = settings.LogisticL2Regularization
                }));
        // Numeric class IDs are sorted explicitly, independently of the first label encountered.
        var estimator = context.Transforms.Conversion.MapValueToKey(nameof(TechnicalTrendInput.Label),
            keyOrdinality: ValueToKeyMappingEstimator.KeyOrdinality.ByValue).Append(classifier);
        var pipeline = estimator.Fit(training);
        var calibration = context.Data.LoadFromEnumerable(split.Calibration.Select(Input));
        var scores = context.Data.CreateEnumerable<TechnicalTrendOutput>(pipeline.Transform(calibration), false)
            .Select(row => row.Score).ToArray();
        var trainingScores = context.Data.CreateEnumerable<TechnicalTrendOutput>(pipeline.Transform(training), false)
            .Select(row => row.Score).ToArray();
        using var memory = new MemoryStream();
        context.Model.Save(pipeline, training.Schema, memory);
        return (memory.ToArray(), scores, trainingScores);
    }

    private static double[] Frequencies(TechnicalMlRow[] rows, TechnicalTrendProtocol protocol) =>
        Enumerable.Range(0, protocol.ClassNames.Count).Select(label => rows.Count(row => protocol.ClassifyValidated(row.ForwardReturn!.Value) == label) / (double)rows.Length).ToArray();

    private static void ValidatePartition(TechnicalMlRow[] rows, TechnicalTrendProtocol protocol, bool training = true)
    {
        var separateSupport = !training && protocol.Support is not null;
        var minimumRows = separateSupport ? protocol.Support!.MinimumCalibrationRows : protocol.ClassNames.Count * protocol.MinimumClassSupport;
        if (rows is null || rows.Length < minimumRows
            || rows.Any(row => row is null || string.IsNullOrWhiteSpace(row.Symbol) || row.Features is null
                || row.Features.Length != TechnicalMlDataset.FeatureCount || row.Features.Any(value => !float.IsFinite(value))
                || row.ForwardReturn is null || !double.IsFinite(row.ForwardReturn.Value)
                || row.LabelEndAt is null || row.LabelEndAt <= row.AsOf)
            || rows.GroupBy(row => (row.Symbol, row.AsOf)).Any(group => group.Count() > 1)
            || (!separateSupport && Enumerable.Range(0, protocol.ClassNames.Count).Any(label => rows.Count(row => protocol.ClassifyValidated(row.ForwardReturn!.Value) == label) < protocol.MinimumClassSupport))
            || separateSupport && !protocol.Support!.Accepts(rows, protocol, "Calibration"))
        {
            throw new ArgumentException("Each fitting partition needs unique finite mature rows and the declared minimum support in every class.");
        }
    }
}


