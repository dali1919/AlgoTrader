namespace AlgoTrader.Domain;

/// <summary>Cash is in price currency per share held immediately before the event.</summary>
public sealed record GrossReturnAction(DateOnly ExSession, decimal NewSharesPerOldShare, decimal CashPerOldShare);
