using AlgoTrader.MachineLearning;

namespace AlgoTrader.Technical.ML;

public sealed record TechnicalMlProtocol(int HorizonSessions = 63, double TargetReturn = 0.05,
    double RoundTripCostBps = 20, int Seed = 1919, string TargetKind = "AbsoluteNetReturn",
    string? BenchmarkSymbol = null, double BenchmarkCostBps = 0, string Currency = "USD")
{
    public const string TargetDefinition = "NextOpenToHorizonCloseNetReturnExceedsThreshold";
    public string TargetId => new MlTargetDefinition(TargetKind, HorizonSessions, TargetReturn,
        BenchmarkSymbol, RoundTripCostBps, BenchmarkCostBps, Currency, "SplitAdjustedOHLCNoDividends").Id;

    public void Validate()
    {
        if (HorizonSessions < 1 || !double.IsFinite(TargetReturn) || TargetReturn <= -1
            || !double.IsFinite(RoundTripCostBps) || RoundTripCostBps < 0 || RoundTripCostBps >= 10000
            || !double.IsFinite(BenchmarkCostBps) || BenchmarkCostBps < 0 || BenchmarkCostBps >= 10000
            || TargetKind is not ("AbsoluteNetReturn" or "BenchmarkExcessReturn")
            || TargetKind == "BenchmarkExcessReturn" && string.IsNullOrWhiteSpace(BenchmarkSymbol)
            || TargetKind == "AbsoluteNetReturn" && BenchmarkSymbol is not null || string.IsNullOrWhiteSpace(Currency))
        {
            throw new ArgumentException("Explicit target kind, horizon, benchmark and finite cost conventions are required.");
        }
    }
}
