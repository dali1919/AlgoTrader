namespace AlgoTrader.Domain;

public sealed record ResearchBaselineProtocol(string Id = "lot6-market-baseline-v1", int HorizonSessions = 5,
    int LookbackSessions = 90, double ShockThreshold = 4, int EmbargoSessions = 5,
    int Epochs = 350, double LearningRate = 0.04, double L2 = 0.01,
    int MinimumTrainingRows = 100, int MinimumClassRows = 50);
