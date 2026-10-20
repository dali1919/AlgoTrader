using AlgoTrader.Prediction;

namespace AlgoTrader.HostV6;

public sealed record StaticForwardCampaignRequest(StaticForwardObservation[] Observations,
    Dictionary<string, DateTimeOffset[]> Sessions, StaticForwardCampaignFold[] Folds,
    StaticForwardOptions Options, string SourceFingerprint, double InnerTrainingFraction = 0.8,
    int InnerEmbargoSessions = 5);
