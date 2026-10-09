namespace AlgoTrader.Domain;

public record ResearchMission(string Name, string Query, int MaxResults = 5);
