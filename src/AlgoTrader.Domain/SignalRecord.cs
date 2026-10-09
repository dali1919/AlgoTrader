namespace AlgoTrader.Domain;

public record SignalRecord(string Id, string DocumentId, string Model, string Json, DateTimeOffset CreatedAt);
