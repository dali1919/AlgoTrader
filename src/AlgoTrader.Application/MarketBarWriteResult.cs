namespace AlgoTrader.Application;

public sealed record MarketBarWriteResult(int Inserted, int Updated, int Unchanged)
{
    public int Affected => Inserted + Updated;
}
