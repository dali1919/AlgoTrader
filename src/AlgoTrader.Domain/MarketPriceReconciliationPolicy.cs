namespace AlgoTrader.Domain;

public sealed record MarketPriceReconciliationPolicy(double AbsoluteTolerance, double RelativeTolerance,
    bool CompareAdjustedClose = false);
