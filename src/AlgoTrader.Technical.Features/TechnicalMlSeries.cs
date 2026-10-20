namespace AlgoTrader.Technical.ML;

public sealed record TechnicalMlSeries(string Symbol, string PriceConvention, TechnicalMlBar[] Bars, string Currency = "USD");
