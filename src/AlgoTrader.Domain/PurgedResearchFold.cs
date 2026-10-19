namespace AlgoTrader.Domain;

public sealed record PurgedResearchFold(TrainingSampleKey[] Training, TrainingSampleKey[] Test);
