namespace AlgoTrader.Prediction;

internal static class LogisticModelFitter
{
    internal static DiscoveryClassifier Fit(double[][] features, bool[] outcomes, int epochs, double learningRate, double penalty)
    {
        var count = features[0].Length;
        var means = Enumerable.Range(0, count).Select(j => features.Average(row => row[j])).ToArray();
        var scales = Enumerable.Range(0, count).Select(j =>
        {
            var scale = Math.Sqrt(features.Average(row => Math.Pow(row[j] - means[j], 2)));
            return scale < 1e-10 ? 1 : scale;
        }).ToArray();
        var weights = new double[count + 1];
        var prevalence = Math.Clamp(outcomes.Average(value => value ? 1.0 : 0.0), 1e-5, 1 - 1e-5);
        weights[0] = Math.Log(prevalence / (1 - prevalence));
        var model = new DiscoveryClassifier(weights, means, scales);
        for (var epoch = 0; epoch < epochs; epoch++)
        {
            var gradient = new double[count + 1];
            for (var index = 0; index < features.Length; index++)
            {
                var row = features[index];
                var delta = model.Predict(row) - (outcomes[index] ? 1 : 0);
                gradient[0] += delta;
                for (var j = 0; j < count; j++)
                {
                    gradient[j + 1] += delta * ((row[j] - means[j]) / scales[j]);
                }
            }
            weights[0] -= learningRate * gradient[0] / features.Length;
            for (var j = 1; j <= count; j++)
            {
                weights[j] -= learningRate * (gradient[j] / features.Length + penalty * weights[j]);
            }
        }
        return model;
    }
}
