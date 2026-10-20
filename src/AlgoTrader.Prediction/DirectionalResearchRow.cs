using AlgoTrader.Domain;

namespace AlgoTrader.Prediction;

public sealed record DirectionalResearchRow(string Symbol, DateTimeOffset AsOf, double ReferenceLevel,
    double LowerLevel, double UpperLevel, double LogHalfWidth, double[] Features,
    DateTimeOffset? OutcomeKnownAt, double? ForwardLogReturn, MarketDirection? Outcome);
