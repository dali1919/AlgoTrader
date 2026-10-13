namespace AlgoTrader.Domain;

public sealed record UniverseMembership(string UniverseId, string ResearchAssetId,
    DateOnly ValidFrom, DateOnly? ValidTo = null);
