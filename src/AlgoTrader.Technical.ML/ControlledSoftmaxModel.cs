namespace AlgoTrader.Technical.ML;

internal sealed record ControlledSoftmaxModel(double[] Mean, double[] Scale, double[][] Weights,
    double FeatureClip, ControlledTrainingTrace[] Trace, string Schema = "ControlledSoftmax-v1")
{
    internal double[] Predict(float[] features)
    {
        if (Schema != "ControlledSoftmax-v1" || Mean is null || Scale is null || Weights is null
            || Mean.Length == 0 || Scale.Length != Mean.Length || Weights.Length < 2
            || Mean.Any(value => !double.IsFinite(value)) || Scale.Any(value => !double.IsFinite(value) || value <= 0)
            || Weights.Any(row => row is null || row.Length != Mean.Length + 1 || row.Any(value => !double.IsFinite(value)))
            || !double.IsFinite(FeatureClip) || FeatureClip <= 0 || features is null || features.Length != Mean.Length
            || features.Any(value => !float.IsFinite(value)))
        {
            throw new ArgumentException("An intact finite controlled softmax artifact and matching features are required.");
        }
        var input = new double[Mean.Length + 1];
        for (var j = 0; j < Mean.Length; j++)
        {
            input[j] = Math.Clamp((features[j] - Mean[j]) / Scale[j], -FeatureClip, FeatureClip);
        }
        input[^1] = 1;
        return ControlledSoftmaxTrainer.Probabilities(input, Weights);
    }
}
