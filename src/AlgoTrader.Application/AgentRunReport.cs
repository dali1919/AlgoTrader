using AlgoTrader.Domain;

namespace AlgoTrader.Application;

public sealed record AgentRunReport(int Searches, int Documents, int Extracted, int Skipped, string[] Queries);
