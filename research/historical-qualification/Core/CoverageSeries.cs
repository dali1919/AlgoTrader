namespace HistoricalQualification;

public sealed record CoverageSeries(string Provider, string Symbol, DateOnly[] ExpectedSessions,
    DateOnly[] ObservedSessions, string SourceSha256, string CalendarEvidence, bool TerminalEventsResolved);
