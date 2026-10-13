namespace AlgoTrader.MarketData;

public sealed record MarketAssetCoverage(
    string Symbol,
    string TradingCalendarId,
    DateOnly RequestedFrom,
    DateOnly RequestedTo,
    DateOnly? FirstObserved,
    DateOnly? LastObserved,
    int ExpectedSessions,
    int ObservedSessions,
    double CoverageRatio,
    DateOnly[] MissingSessions,
    bool HasReferenceCalendar,
    bool IsComplete,
    string[] Warnings,
    DateOnly[]? UnexpectedSessions = null);
