namespace AlgoTrader.Technical.ML;

public sealed record TechnicalTrendForecast(string Symbol, DateTimeOffset AsOf, string Currency,
    string PriceConvention, string PredictiveValidation, TechnicalMarketContext Context, TechnicalTrendHorizonForecast[] Horizons);
