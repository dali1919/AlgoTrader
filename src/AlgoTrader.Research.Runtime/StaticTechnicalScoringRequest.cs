using AlgoTrader.Prediction;

namespace AlgoTrader.HostV6;

public sealed record StaticTechnicalScoringRequest(string AssetId, DateTimeOffset DecisionAt,
    StaticTechnicalBar[] Bars);
