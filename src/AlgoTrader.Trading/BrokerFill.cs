namespace AlgoTrader.Trading;

public sealed record BrokerFill(string ClientOrderId, string Symbol, string Side, double Quantity, double Price, DateTimeOffset FilledAt);
