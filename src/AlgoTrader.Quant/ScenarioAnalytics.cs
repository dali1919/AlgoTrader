namespace AlgoTrader.Quant;

public static class ScenarioAnalytics
{
    public static ScenarioResult Evaluate(double[] probabilities, double[][] assetReturns, double[] portfolioWeights)
    {
        if (probabilities.Length == 0 || probabilities.Length != assetReturns.Length || portfolioWeights.Length == 0 || assetReturns.Any(x => x.Length != portfolioWeights.Length) || probabilities.Any(x => x < 0 || !double.IsFinite(x)) || Math.Abs(probabilities.Sum() - 1) > 1e-8 || portfolioWeights.Any(x => x < 0 || !double.IsFinite(x)) || Math.Abs(portfolioWeights.Sum() - 1) > 1e-8)
        {
            throw new ArgumentException("Invalid scenarios or weights");
        }

        var r = assetReturns.Select(x => x.Zip(portfolioWeights, (a, w) => a * w).Sum()).ToArray();
        double mu = r.Zip(probabilities, (v, p) => v * p).Sum();
        return new(mu, r.Zip(probabilities, (v, p) => p * (v - mu) * (v - mu)).Sum(), r.Zip(probabilities, (v, p) => v < 0 ? p : 0).Sum(), r);
    }
}
