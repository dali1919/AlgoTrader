namespace AlgoTrader.Fundamental.Research;

public sealed record MetaAblationObservation(string Symbol, DateTimeOffset DecisionAt, string Fold, string Cohort,
    int Class, string Selected, Dictionary<string, double[]> Forecasts);
