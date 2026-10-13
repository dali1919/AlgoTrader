namespace AlgoTrader.Domain;

public sealed record CalendarDay(DateOnly Date, DateTimeOffset? OpenUtc, DateTimeOffset? CloseUtc, string? ClosureReason = null);
