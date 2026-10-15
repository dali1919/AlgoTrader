namespace AlgoTrader.Trading;

public sealed record OrderOutboxMessage(Guid Id, string EventType, string JsonPayload, DateTime CreatedUtc, int Attempts);
