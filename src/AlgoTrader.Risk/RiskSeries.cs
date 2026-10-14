using AlgoTrader.Domain;

namespace AlgoTrader.Risk;

public sealed record RiskSeries(string Symbol, NativeMarketObservation[] Observations);
