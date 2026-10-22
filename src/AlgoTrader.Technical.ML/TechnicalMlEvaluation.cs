namespace AlgoTrader.Technical.ML;

public sealed record TechnicalMlEvaluation(string FoldId, TechnicalMlAlgorithm Algorithm, string ModelId, int Count, double Brier, double FrequencyBrier,
    double LogLoss, TechnicalMlCalibrationBin[] CalibrationBins, TechnicalMlPrediction[] Predictions)
{
    public static TechnicalMlEvaluation Evaluate(TechnicalMlModel model, TechnicalMlRow[] rows,
        ITechnicalMlPredictor predictor, string foldId = "unspecified")
    {
        if (rows.Length == 0 || rows.Any(row => row.Label is null || row.LabelEndAt is null))
        {
            throw new ArgumentException("Evaluation requires mature out-of-sample labels.");
        }
        var probabilities = predictor.PredictMany(model, rows);
        var predictions = rows.Select((row, i) => new TechnicalMlPrediction(row.Symbol, row.AsOf,
            probabilities[i], row.Label!.Value, row.LabelEndAt!.Value)).ToArray();
        var brier = predictions.Average(row => Math.Pow(row.Probability - (row.Outcome ? 1 : 0), 2));
        var reference = predictions.Average(row => Math.Pow(model.TrainingPrevalence - (row.Outcome ? 1 : 0), 2));
        var logLoss = predictions.Average(row => -Math.Log(row.Outcome
            ? Math.Clamp(row.Probability, 1e-15, 1 - 1e-15) : Math.Clamp(1 - row.Probability, 1e-15, 1 - 1e-15)));
        var bins = Enumerable.Range(0, 10).Select(index =>
        {
            var lower = index / 10.0;
            var upper = (index + 1) / 10.0;
            var members = predictions.Where(row => row.Probability >= lower && (row.Probability < upper || index == 9)).ToArray();
            return new TechnicalMlCalibrationBin(lower, upper, members.Length,
                members.Length == 0 ? null : members.Average(row => row.Probability),
                members.Length == 0 ? null : members.Average(row => row.Outcome ? 1.0 : 0.0));
        }).ToArray();
        return new(foldId, model.Algorithm, model.Id, rows.Length, brier, reference, logLoss, bins, predictions);
    }
}
