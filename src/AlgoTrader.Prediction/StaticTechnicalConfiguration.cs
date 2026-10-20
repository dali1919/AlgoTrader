namespace AlgoTrader.Prediction;

public sealed class StaticTechnicalConfiguration
{
    public string Version { get; set; } = "static-technical-v1";
    public DateTimeOffset AvailableAt { get; set; } = DateTimeOffset.MinValue;
    public Dictionary<string, Dictionary<string, double>> FactorWeights
    {
        get; set;
    } = new(StringComparer.Ordinal)
    {
        ["Bull"] = new()
        {
            ["Trend"] = 0.40,
            ["Momentum"] = 0.30,
            ["Volume"] = 0.10,
            ["Structure"] = 0.20
        },
        ["Bear"] = new()
        {
            ["Trend"] = 0.40,
            ["Momentum"] = 0.30,
            ["Volume"] = 0.10,
            ["Structure"] = 0.20
        },
        ["Sideways"] = new()
        {
            ["Trend"] = 0.15,
            ["Momentum"] = 0.25,
            ["Volume"] = 0.15,
            ["Structure"] = 0.45
        },
        ["Transition"] = new()
        {
            ["Trend"] = 0.30,
            ["Momentum"] = 0.30,
            ["Volume"] = 0.15,
            ["Structure"] = 0.25
        }
    };
    public Dictionary<string, Dictionary<string, double>> VariableWeights
    {
        get; set;
    } = new(StringComparer.Ordinal)
    {
        ["Trend"] = new()
        {
            ["Sma50Distance"] = 0.25,
            ["Sma500Distance"] = 0.25,
            ["Sma50Slope"] = 0.30,
            ["Sma500Slope"] = 0.20
        },
        ["Momentum"] = new()
        {
            ["Rsi14"] = 0.30,
            ["MacdHistogram"] = 0.30,
            ["Roc20"] = 0.20,
            ["Roc60"] = 0.20
        },
        ["Volume"] = new()
        {
            ["Obv20"] = 0.60,
            ["VolumeTrend"] = 0.40
        },
        ["Structure"] = new()
        {
            ["HigherHigh"] = 0.50,
            ["HigherLow"] = 0.50
        },
        ["Volatility"] = new()
        {
            ["Atr14"] = 0.40,
            ["HistoricalVolatility20"] = 0.35,
            ["BollingerWidth20"] = 0.25
        }
    };
    public StaticTechnicalParameters Parameters { get; set; } = new();
}
