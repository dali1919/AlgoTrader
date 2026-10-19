using AlgoTrader.Domain;

namespace AlgoTrader.HostV6;

public sealed record StoredMarketInputSnapshot(string TemporalMode, DateTimeOffset KnownByUtc,
    string SelectionPolicy, NativeMarketObservation[] Revisions, IReadOnlyDictionary<string, string[]> ProviderPriority)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ReferenceEligibilityPolicy
    {
        get;
        init;
    }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, MarketPriceReconciliationPolicy>? ReconciliationPolicies
    {
        get;
        init;
    }
}

