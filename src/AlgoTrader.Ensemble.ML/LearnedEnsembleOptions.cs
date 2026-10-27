using System.Text.Json.Serialization;
namespace AlgoTrader.Ensemble.ML;

public sealed record LearnedEnsembleOptions(double L2 = 0.1, int MaximumIterations = 200,
    int MinimumClassSupport = 10, int MinimumTrainingDates = 60, int MinimumCalibrationRows = 60,
    int MinimumCalibrationDates = 40, double CalibrationFraction = 0.25,
    double ProbabilityFloor = 1e-12, int Seed = 1919,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? CalibrationMonths = null)
{
    public void Validate()
    {
        if (CalibrationMonths is < 1 or > 36 || !double.IsFinite(L2) || L2 <= 0 || L2 > float.MaxValue || MaximumIterations < 1
            || MinimumClassSupport < 1 || MinimumTrainingDates < 2 || MinimumCalibrationRows < 2
            || MinimumCalibrationDates < 2 || !double.IsFinite(CalibrationFraction) || CalibrationFraction is <= 0 or >= 1
            || !double.IsFinite(ProbabilityFloor) || ProbabilityFloor is <= 0 or >= 0.01)
        {
            throw new ArgumentException("Finite regularization, independent calibration and explicit support are required.");
        }
    }
}
