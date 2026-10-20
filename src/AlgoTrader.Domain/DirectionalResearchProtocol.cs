namespace AlgoTrader.Domain;

public sealed record DirectionalResearchProtocol(
    string Id = "directional-adaptive-stability-v1",
    int HorizonSessions = 5,
    int LookbackSessions = 90,
    int TrendSessions = 20,
    double MinimumMove = 0.005,
    double VolatilityMultiplier = 0.5,
    double TrendMultiplier = 0.5,
    int EmbargoSessions = 5,
    int Epochs = 120,
    double LearningRate = 0.05,
    double L2 = 0.01,
    int MinimumTrainingRows = 100,
    int MinimumClassRows = 25);
