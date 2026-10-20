namespace AlgoTrader.Domain;

public sealed record ResearchBaselineSeries(string Symbol, string InstrumentId, string CatalogVersionId,
    string CalendarId, string SourceSha256, ResearchSessionPoint[] Points);
