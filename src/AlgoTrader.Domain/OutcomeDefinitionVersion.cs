namespace AlgoTrader.Domain;

// HorizonDays counts calendar days from the observation timestamp.
public sealed record OutcomeDefinitionVersion(string Id, int HorizonDays, string Definition);
