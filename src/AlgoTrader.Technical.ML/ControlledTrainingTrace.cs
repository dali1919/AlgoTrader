namespace AlgoTrader.Technical.ML;

public sealed record ControlledTrainingTrace(int Block, double Penalty, double NextPenalty,
    double ProbabilityDrift, double CrossEntropy, int Backtracks, int RejectedSteps, bool Warmup);
