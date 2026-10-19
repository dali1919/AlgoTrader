namespace AlgoTrader.Domain;

public sealed record GrossReturnPrice(DateOnly Session, decimal RawClose);
