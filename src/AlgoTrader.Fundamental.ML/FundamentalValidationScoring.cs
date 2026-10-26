namespace AlgoTrader.Fundamental.ML;

public static class FundamentalValidationScoring
{
    public static double[][] ScoreRaw(FundamentalModelArtifact model, FundamentalTrainingRow[] validation)
    {
        if (validation is null || validation.Any(row => row is null || row.Class < 0 || row.Class >= model.Options.ClassOrder.Length
            || row.LabelAvailableAt <= row.Features.DecisionAt))
        {
            throw new ArgumentException("Valid raw inner-validation rows are required.");
        }
        // Deliberately returns no calibrated probabilities: this partition fitted the temperature.
        return new FundamentalPredictor().PredictRawValidation(model, validation.Select(row => row.Features).ToArray());
    }
}
