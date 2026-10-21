namespace AlgoTrader.Technical.ML;

public sealed record TechnicalTrendCandidateScore(string Mode, double InverseTemperature, double LogLoss, double BrierScore);
