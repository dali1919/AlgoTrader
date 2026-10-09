namespace AlgoTrader.Trading;

public sealed record BrokerOrder(string ClientOrderId, string Symbol, string Side, double Quantity, double? LimitPrice = null);
