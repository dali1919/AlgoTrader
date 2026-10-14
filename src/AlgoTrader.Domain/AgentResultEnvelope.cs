namespace AlgoTrader.Domain;

public sealed record AgentResultEnvelope(string Id, string Agent, AnalysisContext Context, string Status,
    string PayloadSchema, string PayloadJson, DateTimeOffset RecordedAtUtc, string[] Reasons, string[] ParentResultIds);
