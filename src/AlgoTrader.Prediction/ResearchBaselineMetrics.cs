namespace AlgoTrader.Prediction;

public sealed record ResearchBaselineMetrics(int Count, int Positives, double Prevalence, double Brier,
    double GlobalBaselineBrier, double AssetBaselineBrier, double? GlobalSkill, double? AssetSkill,
    double LogLoss, double? AveragePrecision, CalibrationBin[] Calibration);
