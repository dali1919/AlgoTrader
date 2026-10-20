namespace AlgoTrader.Prediction;

public sealed record StaticForwardOptions
{
    public string TargetId { get; init; } = "directional-adaptive-stability-v1";
    public int HorizonSessions { get; init; } = 5;
    public string Feature { get; init; } = "StateScore";
    public double BinPriorStrength { get; init; } = 50;
    public double AssetPriorStrength { get; init; } = 100;
    public int MinimumCellSupport { get; init; } = 25;
    public int MinimumAssetSupport { get; init; } = 50;
    public int MinimumGlobalSupport { get; init; } = 25;
    public string ProtocolFingerprint { get; init; } = string.Empty;
}
