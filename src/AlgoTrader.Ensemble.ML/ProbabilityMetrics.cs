namespace AlgoTrader.Ensemble.ML;

public sealed record ProbabilityMetrics(int Rows, double LogLoss, double Brier, double Accuracy)
{
    public static ProbabilityMetrics Compute(double[][] probabilities, int[] labels, double floor = 1e-12)
    {
        if (probabilities is null || labels is null || probabilities.Length == 0 || probabilities.Length != labels.Length
            || !double.IsFinite(floor) || floor is <= 0 or >= 1
            || probabilities.Any(row => row is null || row.Length < 2 || row.Length != probabilities[0].Length
                || row.Any(value => !double.IsFinite(value) || value is < 0 or > 1) || Math.Abs(row.Sum() - 1) > 1e-9)
            || labels.Where((label, index) => label < 0 || label >= probabilities[index].Length).Any())
        {
            throw new ArgumentException("Matching finite distributions and ordered labels are required.");
        }
        var logLoss = probabilities.Select((row, index) => -Math.Log(Math.Max(floor, row[labels[index]]))).Average();
        var brier = probabilities.Select((row, index) => row.Select((value, label) => Math.Pow(value - (label == labels[index] ? 1 : 0), 2)).Sum()).Average();
        var accuracy = probabilities.Select((row, index) => Array.IndexOf(row, row.Max()) == labels[index] ? 1.0 : 0).Average();
        return new(labels.Length, logLoss, brier, accuracy);
    }
}
