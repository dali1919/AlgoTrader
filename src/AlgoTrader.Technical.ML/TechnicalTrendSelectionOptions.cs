namespace AlgoTrader.Technical.ML;

public sealed record TechnicalTrendSelectionOptions(bool Enabled = true, double ValidationFraction = .5,
    int MinimumValidationDates = 20, double MinimumLogLossImprovement = 0, double MinimumBrierImprovement = 0)
{
    public void Validate()
    {
        if (!double.IsFinite(ValidationFraction) || ValidationFraction is <= 0 or >= 1 || MinimumValidationDates < 1
            || !double.IsFinite(MinimumLogLossImprovement) || MinimumLogLossImprovement < 0
            || !double.IsFinite(MinimumBrierImprovement) || MinimumBrierImprovement < 0)
        {
            throw new ArgumentException("An inner temporal fraction in (0,1), positive date support and finite nonnegative score margins are required.");
        }
    }
}
