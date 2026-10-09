using Microsoft.Data.Sqlite;

namespace AlgoTrader.HostV6;

public sealed record ResearchPortfolioRequest(AlgoTrader.Prediction.MarketObservation[] Market, AlgoTrader.Prediction.WalkForwardPoint[] Forecasts, string BaseCurrency, bool TradablePricesConfirmed, AlgoTrader.Prediction.PortfolioSettings? Settings = null);
