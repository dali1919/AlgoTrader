namespace AlgoTrader.Technical.ML;

public sealed record TechnicalMlProtocol(int HorizonSessions = 63, double TargetReturn = 0.05,
    double RoundTripCostBps = 20, int Seed = 1919)
{
    public const string TargetDefinition = "NextOpenToHorizonCloseNetReturnExceedsThreshold";

    public void Validate()
    {
        if (HorizonSessions < 1 || !double.IsFinite(TargetReturn) || TargetReturn <= -1
            || !double.IsFinite(RoundTripCostBps) || RoundTripCostBps < 0 || RoundTripCostBps >= 10000)
        {
            throw new ArgumentException("Invalid ML horizon, return threshold or round-trip cost.");
        }
    }
}
