namespace AlgoTrader.Fundamental.Features;

public sealed class FundamentalAsOfIndex
{
    private readonly FundamentalFactVersion[] _facts;
    private readonly FundamentalKnowledgeMode _mode;
    private readonly DateTimeOffset[] _transitions;
    private readonly Dictionary<(string Issuer, int Transition), FundamentalFactVersion[]> _cache = new();

    public FundamentalAsOfIndex(FundamentalFactVersion[] facts, FundamentalKnowledgeMode mode)
    {
        ArgumentNullException.ThrowIfNull(facts);
        _facts = facts.ToArray();
        _mode = mode;
        FundamentalAsOfReader.Read(_facts, "validation", DateTimeOffset.MinValue, mode);
        _transitions = facts.Select(fact => mode == FundamentalKnowledgeMode.StrictObservedAsOf && fact.FirstObservedAt > fact.AvailableFrom
            ? fact.FirstObservedAt : fact.AvailableFrom).Distinct().OrderBy(time => time).ToArray();
    }

    public FundamentalFactVersion[] Read(string issuer, DateTimeOffset decision)
    {
        var position = Array.BinarySearch(_transitions, decision);
        position = position >= 0 ? position - 1 : ~position - 1;
        if (position < 0)
        {
            return [];
        }
        var key = (issuer, position);
        lock (_cache)
        {
            if (!_cache.TryGetValue(key, out var eligible))
            {
                eligible = FundamentalAsOfReader.Read(_facts, issuer, _transitions[position].AddTicks(1), _mode);
                _cache.Add(key, eligible);
            }
            return eligible.ToArray();
        }
    }
}
