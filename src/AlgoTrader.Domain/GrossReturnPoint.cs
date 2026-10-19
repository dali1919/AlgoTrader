namespace AlgoTrader.Domain;

public sealed record GrossReturnPoint(DateOnly Session, decimal SplitOnlyIndex, decimal GrossReinvestmentIndex);
