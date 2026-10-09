using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

public sealed record LearningSettings(int MaxAssets = 500, int PrecursorDays = 30, int ForecastDays = 10, int StepDays = 10, int MinimumTrainingRows = 100, int EmbargoDays = 10, int MinimumDocumentFrequency = 3, int MaximumFeatures = 32, int MinimumTestRows = 20, double ShockThreshold = 4.0, int Lookback = 90, int MinHistory = 40, ShockTarget Target = ShockTarget.Downside, FeatureSet Features = FeatureSet.Combined, DateTimeOffset? FrozenTrainingCutoff = null);
