namespace AlgoTrader.Prediction;

public sealed record ResearchBaselineUncertainty(int BlockSessions, int Replicates, int Seed,
    double LowerBrierDifference, double UpperBrierDifference);
