namespace AlgoTrader.Domain;

public sealed record TrainingFeatureObservation(string EventId, DateTimeOffset AsOf, DateTimeOffset AvailableAt, double[] Values);
