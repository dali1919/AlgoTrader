namespace AlgoTrader.Technical.ML;

public sealed record TechnicalTrendEvaluation(string Fold, string TargetId, string ModelId, string Horizon,
    int HorizonSessions, TechnicalMlAlgorithm Algorithm, int Rows, double LogLoss, double BrierScore,
    double BaselineLogLoss, double BaselineBrierScore, int[][] ConfusionMatrix, TechnicalTrendClassMetrics[] Classes)
{
    public static TechnicalTrendEvaluation Evaluate(TechnicalTrendModel model, TechnicalMlRow[] rows,
        ITechnicalTrendPredictor predictor, string fold, DateTimeOffset evaluationCutoff)
    {
        if (rows is null || rows.Length == 0 || string.IsNullOrWhiteSpace(fold)
            || rows.Any(row => row is null || row.ForwardReturn is null || !double.IsFinite(row.ForwardReturn.Value)
                || row.LabelEndAt is null || row.LabelEndAt <= row.AsOf || row.LabelEndAt > evaluationCutoff)
            || rows.GroupBy(row => (row.Symbol, row.AsOf)).Any(group => group.Count() > 1))
        {
            throw new ArgumentException("A nonempty unique mature out-of-sample evaluation partition is required.");
        }
        var probabilities = predictor.PredictMany(model, rows);
        var labels = rows.Select(row => model.Protocol.Classify(row.ForwardReturn!.Value)).ToArray();
        var baseline = rows.Select(row => model.AssetTrainingFrequencies.GetValueOrDefault(row.Symbol) ?? model.TrainingFrequencies).ToArray();
        double Brier(double[] values, int label) => values.Select((value, index) => Math.Pow(value - (index == label ? 1 : 0), 2)).Sum();
        var classCount = model.Protocol.ClassNames.Count;
        var floor = model.Protocol.CalibrationOptions.ProbabilityFloor;
        var confusion = Enumerable.Range(0, classCount).Select(_ => new int[classCount]).ToArray();
        for (var i = 0; i < rows.Length; i++)
        {
            var predicted = Enumerable.Range(0, classCount).MaxBy(label => probabilities[i][label]);
            confusion[labels[i]][predicted]++;
        }
        return new(fold, model.Protocol.TargetId, model.Id, model.Protocol.Name, model.Protocol.HorizonSessions, model.Algorithm,
            rows.Length, probabilities.Select((values, i) => -Math.Log(Math.Max(floor, values[labels[i]]))).Average(),
            probabilities.Select((values, i) => Brier(values, labels[i])).Average(),
            baseline.Select((values, i) => -Math.Log(Math.Max(floor, values[labels[i]]))).Average(),
            baseline.Select((values, i) => Brier(values, labels[i])).Average(), confusion,
            Enumerable.Range(0, classCount).Select(label => new TechnicalTrendClassMetrics(model.Protocol.ClassNames[label],
                labels.Count(value => value == label), probabilities.Select((values, i) => Math.Pow(values[label] - (labels[i] == label ? 1 : 0), 2)).Average(),
                probabilities.Average(values => values[label]), labels.Count(value => value == label) / (double)rows.Length)).ToArray());
    }
}
