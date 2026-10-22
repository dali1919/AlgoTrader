namespace AlgoTrader.Technical.ML;

public sealed record TechnicalMarketContext(double Trend, double Momentum, double Volatility,
    double? Volume, double Structure, string Kind = "DescriptiveContextNotModelAttribution")
{
    public static TechnicalMarketContext Describe(TechnicalFeatureFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (frame.Features.Length != TechnicalFeatureBuilder.FeatureCount || frame.Features.Any(value => !float.IsFinite(value)))
        {
            throw new ArgumentException("The exact finite technical feature schema is required.");
        }
        var value = frame.Features;
        return new(Math.Tanh(10 * (value[0] + value[1] + value[2]) / 3),
            2 * value[4] - 1, Math.Tanh(20 * value[7]), value[48] == 1 ? value[46] : null,
            Math.Clamp(2 * value[31] - 1, -1, 1));
    }
}
