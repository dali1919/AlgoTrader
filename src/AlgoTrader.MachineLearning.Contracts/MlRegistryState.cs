namespace AlgoTrader.MachineLearning;

public sealed record MlRegistryState(string? CurrentId, string? PreviousId, string? CandidateId, DateTimeOffset? LastAttemptAt);
