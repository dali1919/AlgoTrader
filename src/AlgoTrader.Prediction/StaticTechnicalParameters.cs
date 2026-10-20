namespace AlgoTrader.Prediction;

public sealed record StaticTechnicalParameters
{
    public double Sma50DistanceScale { get; init; } = 2;
    public double Sma500DistanceScale { get; init; } = 4;
    public double Sma50SlopeScale { get; init; } = 1;
    public double Sma500SlopeScale { get; init; } = 1;
    public double RsiScale { get; init; } = 25;
    public double MacdAtrScale { get; init; } = 0.5;
    public double RocVolatilityScale { get; init; } = 2;
    public double VolumeTrendScale { get; init; } = 0.5;
    public double PivotAtrScale { get; init; } = 0.5;
    public double RegimeAtrScale { get; init; } = 4;
    public double RegimeDirectionalThreshold { get; init; } = 0.25;
    public double RegimeSidewaysThreshold { get; init; } = 0.15;
    public int RegimeConfirmationSessions { get; init; } = 3;
    public int PivotRadius { get; init; } = 3;
    public int PivotMaximumAgeSessions { get; init; } = 60;
    public int RiskHistorySessions { get; init; } = 252;
    public double RiskHighThreshold { get; init; } = 0.80;
    public double RiskPenaltyMaximum { get; init; } = 0.50;
    public double CrashReturnThreshold { get; init; } = 0.08;
    public double CrashVolatilityMultiplier { get; init; } = 3;
    public double CrashDrawdownThreshold { get; init; } = 0.10;
    public double MinimumCoverage { get; init; } = 0.70;
    public double MinimumConfidence { get; init; } = 40;
    public double MaximumDataAgeDays { get; init; } = 7;
    public double SessionsPerYear { get; init; } = 252;
}
