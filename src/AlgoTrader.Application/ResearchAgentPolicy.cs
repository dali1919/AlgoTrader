using AlgoTrader.Domain;

namespace AlgoTrader.Application;

public sealed record ResearchAgentPolicy(int MaxSearches = 3, int MaxResultsPerSearch = 5, int MaxDocuments = 10);
