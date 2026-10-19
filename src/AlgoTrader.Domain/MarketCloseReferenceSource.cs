namespace AlgoTrader.Domain;

public sealed record MarketCloseReferenceSource(string InstrumentId, string Symbol, string Currency,
    string CaptureSha256, DateTimeOffset CapturedAtUtc);
