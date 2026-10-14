namespace AlgoTrader.Domain;

public sealed record DocumentReplayRequest(string ItemId, string ReplayKey, int MaxRows = 10000, int MaxTextCharacters = 40000);
