namespace AlgoTrader.Technical.ML;

public sealed record TechnicalTrendSupportOptions(int MinimumCalibrationRows = 120, int MinimumCalibrationDates = 60,
    int MinimumFittingRows = 60, int MinimumFittingDates = 40, int MinimumSelectionRows = 60,
    int MinimumSelectionDates = 40, int MinimumObservedClasses = 2)
{
    public void Validate()
    {
        if (MinimumCalibrationRows < 1 || MinimumCalibrationDates < 1 || MinimumFittingRows < 1
            || MinimumFittingDates < 1 || MinimumSelectionRows < 1 || MinimumSelectionDates < 1
            || MinimumObservedClasses < 2)
        {
            throw new ArgumentException("Explicit positive phase support and at least two observed classes are required.");
        }
    }

    internal bool Accepts(TechnicalMlRow[] rows, TechnicalTrendProtocol protocol, string phase)
    {
        Validate();
        var (minimumRows, minimumDates) = phase switch
        {
            "Calibration" => (MinimumCalibrationRows, MinimumCalibrationDates),
            "Fitting" => (MinimumFittingRows, MinimumFittingDates),
            "Selection" => (MinimumSelectionRows, MinimumSelectionDates),
            _ => throw new ArgumentException("Unknown support phase.")
        };
        return rows.Length >= minimumRows
            && rows.Select(row => row.AsOf.UtcDateTime.Date).Distinct().Count() >= minimumDates
            && rows.Select(row => protocol.ClassifyValidated(row.ForwardReturn!.Value)).Distinct().Count() >= MinimumObservedClasses;
    }
}
