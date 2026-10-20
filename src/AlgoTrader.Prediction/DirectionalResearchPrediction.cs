using AlgoTrader.Domain;

namespace AlgoTrader.Prediction;

public sealed record DirectionalResearchPrediction(string Symbol, DateTimeOffset AsOf, string ModelId,
    double ReferenceLevel, double LowerLevel, double UpperLevel, double LogHalfWidth, double[] Probabilities,
    double[] GlobalBaseline, double[] AssetBaseline, MarketDirection? Outcome, DateTimeOffset? OutcomeKnownAt);
