using System.Text.Json.Serialization;

namespace AlgoTrader.Fundamental.Research;

public sealed record FundamentalSourceCapture(string Path, string ObservedAt, string Sha256, string Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DebtCalculationManifestPath = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DebtCalculationManifestSha256 = null);
