using AlgoTrader.Domain;

namespace AlgoTrader.Prediction;

public sealed record DirectionalClassifier(double[][] Weights, double[] Means, double[] Scales)
{
    public static DirectionalClassifier Fit(double[][] features, MarketDirection[] outcomes, DirectionalResearchProtocol protocol)
    {
        DirectionalResearchIntegrity.Validate(protocol);
        if (features.Length == 0 || outcomes.Length != features.Length || features[0].Length != 7
            || features.Any(row => row.Length != 7 || row.Any(value => !double.IsFinite(value)))
            || outcomes.Any(value => (int)value is < 0 or > 2))
        {
            throw new ArgumentException("Aligned finite seven-feature observations and three-class outcomes are required.");
        }
        var means = Enumerable.Range(0, 7).Select(j => features.Average(row => row[j])).ToArray();
        var scales = Enumerable.Range(0, 7).Select(j => Math.Sqrt(features.Average(row => Math.Pow(row[j] - means[j], 2))))
            .Select(value => value < 1e-10 ? 1 : value).ToArray();
        var standardized = features.Select(row => row.Select((value, j) => (value - means[j]) / scales[j]).ToArray()).ToArray();
        if (standardized.Any(row => row.Any(value => !double.IsFinite(value))))
        {
            throw new ArgumentException("Unbounded training normalization.");
        }
        var weights = Enumerable.Range(0, 3).Select(k => new double[8]).ToArray();
        for (var k = 0; k < 3; k++)
        {
            weights[k][0] = Math.Log(Math.Max(1e-5, (double)outcomes.Count(value => (int)value == k) / outcomes.Length));
        }
        for (var epoch = 0; epoch < protocol.Epochs; epoch++)
        {
            var gradient = Enumerable.Range(0, 3).Select(_ => new double[8]).ToArray();
            for (var i = 0; i < standardized.Length; i++)
            {
                var probabilities = Softmax(weights, standardized[i]);
                for (var k = 0; k < 3; k++)
                {
                    var delta = probabilities[k] - ((int)outcomes[i] == k ? 1 : 0);
                    gradient[k][0] += delta;
                    for (var j = 0; j < 7; j++)
                    {
                        gradient[k][j + 1] += delta * standardized[i][j];
                    }
                }
            }
            for (var k = 0; k < 3; k++)
            {
                for (var j = 0; j < 8; j++)
                {
                    var penalty = j == 0 ? 0 : protocol.L2 * weights[k][j];
                    weights[k][j] -= protocol.LearningRate * (gradient[k][j] / features.Length + penalty);
                }
            }
        }
        return new(weights, means, scales);
    }

    public double[] Predict(double[] features)
    {
        if (features.Length != 7 || Means.Length != 7 || Scales.Length != 7 || Weights.Length != 3
            || features.Concat(Means).Concat(Scales).Any(value => !double.IsFinite(value))
            || Scales.Any(value => value <= 0)
            || Weights.Any(row => row.Length != 8 || row.Any(value => !double.IsFinite(value))))
        {
            throw new ArgumentException("Invalid directional model or feature vector.");
        }
        return Softmax(Weights, features.Select((value, j) => (value - Means[j]) / Scales[j]).ToArray());
    }

    private static double[] Softmax(double[][] weights, double[] features)
    {
        var logits = new double[3];
        for (var k = 0; k < 3; k++)
        {
            logits[k] = weights[k][0];
            for (var j = 0; j < features.Length; j++)
            {
                logits[k] += weights[k][j + 1] * features[j];
            }
        }
        if (logits.Any(value => !double.IsFinite(value)))
        {
            throw new ArgumentException("Unbounded directional score.");
        }
        var maximum = logits.Max();
        var probabilities = logits.Select(value => Math.Exp(value - maximum)).ToArray();
        var total = probabilities.Sum();
        return probabilities.Select(value => value / total).ToArray();
    }
}
