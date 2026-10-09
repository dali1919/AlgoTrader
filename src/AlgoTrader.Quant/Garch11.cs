namespace AlgoTrader.Quant;

public static class Garch11
{
    // Parameterized GARCH(1,1) forecast. Parameters must be estimated/calibrated out-of-sample.
    public static GarchForecast Forecast(IReadOnlyList<double> residuals, double omega, double alpha, double beta, double? lastVariance = null)
    {
        if (residuals.Count < 30 || residuals.Any(x => !double.IsFinite(x)) || omega <= 0 || alpha < 0 || beta < 0 || alpha + beta >= 1)
        {
            throw new ArgumentException("Invalid GARCH parameters or residuals");
        }

        double variance = lastVariance ?? Statistics.Variance(residuals);
        if (variance <= 0)
        {
            throw new ArgumentException("Variance must be positive");
        }

        return new(omega, alpha, beta, omega + alpha * Math.Pow(residuals[^1], 2) + beta * variance);
    }
}
