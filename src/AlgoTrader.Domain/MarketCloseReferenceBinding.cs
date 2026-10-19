namespace AlgoTrader.Domain;

public sealed record MarketCloseReferenceBinding(string InstrumentId, DateOnly Session, string PrimaryContentHash);
