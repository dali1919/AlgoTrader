namespace AlgoTrader.Ensemble.ML;

public sealed record EnsembleForecast(double[] Probabilities, string Mode, double TechnicalWeight,
    string TechnicalModelId, string? FundamentalModelId);
