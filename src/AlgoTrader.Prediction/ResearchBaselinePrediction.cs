namespace AlgoTrader.Prediction;

public sealed record ResearchBaselinePrediction(string Symbol, DateTimeOffset AsOf, string ModelId,
    double Probability, double GlobalBaseline, double AssetBaseline, bool Outcome);
