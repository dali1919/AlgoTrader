namespace AlgoTrader.Technical.ML;

public sealed record TechnicalTrendCalibrationOptions(bool Enabled = true, double MinimumInverseTemperature = 0,
    double MaximumInverseTemperature = 10, int SearchIterations = 80, double ProbabilityFloor = 1e-15)
{
    public void Validate()
    {
        if (!double.IsFinite(MinimumInverseTemperature) || MinimumInverseTemperature < 0
            || !double.IsFinite(MaximumInverseTemperature) || MaximumInverseTemperature <= MinimumInverseTemperature
            || SearchIterations < 1 || !double.IsFinite(ProbabilityFloor) || ProbabilityFloor is <= 0 or >= 1
            || !double.IsFinite(MaximumInverseTemperature * Math.Abs(Math.Log(ProbabilityFloor))))
        {
            throw new ArgumentException("Ordered finite nonnegative calibration bounds, iterations and a probability floor in (0,1) are required.");
        }
    }
}
