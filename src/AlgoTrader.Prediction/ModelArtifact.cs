using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AlgoTrader.Prediction;

public sealed record ModelArtifact(string Id, string Category, DateTimeOffset TrainedAt, DateTimeOffset TrainingCutoff, int FeatureCount, double[] FeatureMeans, double[] FeatureScales, double[] Coefficients, int TrainSamples, int ValidationSamples, double ValidationBrier, double ValidationBaselineBrier, double ValidationLogLoss, double ImpactMean, double ImpactStdDev, int PositiveImpactSamples, string TrainingDataHash, string Status, ModelDatasetManifest? DatasetManifest = null);

