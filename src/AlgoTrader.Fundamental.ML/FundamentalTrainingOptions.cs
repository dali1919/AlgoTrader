namespace AlgoTrader.Fundamental.ML;

public sealed record FundamentalTrainingOptions(string TargetId, int HorizonSessions, string Currency,
    string[] ClassOrder, double L2 = 0.1, int MaximumIterations = 100, int MinimumClassSupport = 10,
    int MinimumCalibrationRows = 120, int MinimumCalibrationDates = 60, int Seed = 1919,
    double MinimumCoverage = 0.66, double ProbabilityFloor = 1e-12)
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(TargetId) || HorizonSessions < 1 || string.IsNullOrWhiteSpace(Currency)
            || ClassOrder is null || ClassOrder.Length < 2 || ClassOrder.Any(string.IsNullOrWhiteSpace)
            || ClassOrder.Distinct().Count() != ClassOrder.Length || !double.IsFinite(L2) || L2 <= 0
            || MaximumIterations < 1 || MinimumClassSupport < 1 || MinimumCalibrationRows < 2
            || MinimumCalibrationDates < 2 || !double.IsFinite(MinimumCoverage) || MinimumCoverage is <= 0 or > 1
            || !double.IsFinite(ProbabilityFloor) || ProbabilityFloor is <= 0 or >= 0.01)
        {
            throw new ArgumentException("Valid target, fitting, coverage and support settings are required.");
        }
    }
}
