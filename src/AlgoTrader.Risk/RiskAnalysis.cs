using AlgoTrader.Domain;

namespace AlgoTrader.Risk;

public sealed record RiskAnalysis(string[] Symbols, DateTimeOffset[] Sessions, AnalysisMetric[] Metrics, double?[][] Correlations, string[] Warnings, bool HasPortfolio)
{
    public DateTimeOffset[] IntervalStarts { get; init; } = [];
    public RiskCalculationOptions? Options
    {
        get; init;
    }
    public int SampleCount => Sessions.Length;
    public string Frequency => "observed-daily-price-intervals";
}
