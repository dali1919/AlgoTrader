namespace AlgoTrader.Prediction;

public sealed record ResearchBaselineModel(string Id, string FoldId, DateTimeOffset TrainingCutoff,
    string TrainingHash, double[] FeatureMeans, double[] FeatureScales, double[] Coefficients,
    int TrainingRows, int PositiveRows, double GlobalPrevalence, Dictionary<string, double> AssetPrevalence);
