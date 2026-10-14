namespace AlgoTrader.Infrastructure;

public sealed record MarketBarRevision(string Id, MarketBarInput Bar, DateTimeOffset CapturedAt);
