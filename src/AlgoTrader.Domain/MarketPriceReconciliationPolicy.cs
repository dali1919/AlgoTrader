using System.Text.Json.Serialization;

namespace AlgoTrader.Domain;

public sealed record MarketPriceReconciliationPolicy(double AbsoluteTolerance, double RelativeTolerance,
    bool CompareAdjustedClose = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? MinimumProviderCount = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool RequireKnownCloseConvention = false);
