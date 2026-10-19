namespace AlgoTrader.Domain;

public sealed record MarketCloseReferencePackage(string RuleVersion, string TemporalMode,
    string PrimaryProvider, string ReferenceProvider, DateOnly From, DateOnly To,
    DateTimeOffset CapturedAtUtc, MarketCloseReferenceSource[] Sources, MarketCloseReferenceBinding[] Rows);
