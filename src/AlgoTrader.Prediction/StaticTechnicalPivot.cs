namespace AlgoTrader.Prediction;

public sealed record StaticTechnicalPivot(string Kind, DateTimeOffset Session, DateTimeOffset AvailableAt, double Price);
