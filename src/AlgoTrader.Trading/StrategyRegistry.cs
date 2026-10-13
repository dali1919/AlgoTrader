using System;
using System.Collections.Generic;
using System.Linq;

namespace AlgoTrader.Trading;

public sealed class StrategyRegistry
{
    private readonly Dictionary<string, Func<IPortfolioStrategy>> _factories = new(StringComparer.OrdinalIgnoreCase);
    public void Register(string id, Func<IPortfolioStrategy> factory)
    {
        if (string.IsNullOrWhiteSpace(id) || factory is null)
        {
            throw new ArgumentException("Invalid strategy id or factory", nameof(id));
        }

        if (!string.Equals(factory().Metadata.Id, id, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Factory metadata id mismatch", nameof(factory));
        }

        if (!_factories.TryAdd(id, factory))
        {
            throw new ArgumentException("Invalid or duplicate strategy id", nameof(id));
        }
    }

    public IPortfolioStrategy Create(string id) => _factories.TryGetValue(id, out var factory) ? factory() : throw new KeyNotFoundException($"Unknown strategy: {id}");
    public IReadOnlyList<StrategyMetadata> List() => _factories.Values.Select(x => x().Metadata).OrderBy(x => x.Id, StringComparer.Ordinal).ToArray();
    public static StrategyRegistry BuiltIn()
    {
        var r = new StrategyRegistry();
        r.Register("momentum", () => new PortfolioMomentum());
        r.Register("sma", () => new PortfolioSma());
        r.Register("event-defensive", () => new EventDefensiveLong());
        return r;
    }
}
