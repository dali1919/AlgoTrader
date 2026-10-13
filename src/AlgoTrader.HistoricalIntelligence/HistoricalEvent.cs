namespace AlgoTrader.HistoricalIntelligence;

public sealed record HistoricalEvent(
    string Id,
    string Category,
    string Region,
    DateTimeOffset OccurredAt,
    DateTimeOffset FirstKnownAt,
    double Severity,
    double? Surprise,
    string SourceUrl,
    string Description);
