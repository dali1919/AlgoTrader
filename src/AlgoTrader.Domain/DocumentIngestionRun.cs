namespace AlgoTrader.Domain;

public sealed record DocumentIngestionRun(string Id, string Provider, string Operation, string SettingsJson,
    DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, int Items, int Pending, int Quarantined);
