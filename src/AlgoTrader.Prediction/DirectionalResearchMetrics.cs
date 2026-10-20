namespace AlgoTrader.Prediction;

public sealed record DirectionalResearchMetrics(int Count, double Brier, double GlobalBaselineBrier,
    double AssetBaselineBrier, double LogLoss, double Accuracy, int[] ClassCounts, int[][] ConfusionMatrix,
    DirectionalCalibrationBin[] Calibration);
