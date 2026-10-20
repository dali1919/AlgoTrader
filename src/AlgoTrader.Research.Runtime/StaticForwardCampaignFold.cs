namespace AlgoTrader.HostV6;

public sealed record StaticForwardCampaignFold(string Id, DateTimeOffset TrainingAsOf,
    Dictionary<string, DateTimeOffset> KnowledgeLimits, StaticForwardEvaluationKey[] EvaluationKeys,
    bool IsLatest = false);
