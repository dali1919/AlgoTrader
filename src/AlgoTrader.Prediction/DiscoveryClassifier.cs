namespace AlgoTrader.Prediction;

internal sealed class DiscoveryClassifier
{
    public double[] Weights
    {
        get;
    }
    public double[] Means
    {
        get;
    }
    public double[] Scales
    {
        get;
    }

    public DiscoveryClassifier(double[] weights, double[] means, double[] scales)
    {
        Weights = weights;
        Means = means;
        Scales = scales;
    }

    public double Predict(double[] features)
    {
        double logit = Weights[0];
        for (int i = 0; i < features.Length; i++)
        {
            logit += Weights[i + 1] * (features[i] - Means[i]) / Scales[i];
        }

        return logit >= 0 ? 1 / (1 + Math.Exp(-logit)) : Math.Exp(logit) / (1 + Math.Exp(logit));
    }
}
