using AlgoTrader.Domain;

namespace AlgoTrader.HostV6;

/// <summary>Explicit derived wealth indexes; original raw observations are never changed.</summary>
public static class GrossReinvestmentSeries
{
    public const string Convention = "ReinvestGrossAtEventClose-v1";

    public static GrossReturnPoint[] Build(IReadOnlyList<GrossReturnPrice> prices, IReadOnlyList<GrossReturnAction> actions)
    {
        if (prices.Count is < 2 or > 100_000 || actions.Count > 100_000)
        {
            throw new InvalidDataException("A bounded window with at least two prices is required.");
        }
        var sessions = new HashSet<DateOnly>();
        for (var index = 0; index < prices.Count; index++)
        {
            var price = prices[index];
            if (price.RawClose <= 0m || !sessions.Add(price.Session)
                || index > 0 && price.Session <= prices[index - 1].Session)
            {
                throw new InvalidDataException("Raw closes must be positive, unique and ordered by session.");
            }
        }
        var events = new Dictionary<DateOnly, GrossReturnAction>();
        foreach (var action in actions)
        {
            if (action.NewSharesPerOldShare <= 0m || action.CashPerOldShare < 0m
                || action.ExSession == prices[0].Session || !sessions.Contains(action.ExSession)
                || !events.TryAdd(action.ExSession, action))
            {
                throw new InvalidDataException("Actions require positive split ratios, nonnegative pre-event cash and unique priced intervals.");
            }
        }
        var splitShares = 1m;
        var grossShares = 1m;
        var initialClose = prices[0].RawClose;
        var output = new GrossReturnPoint[prices.Count];
        output[0] = new(prices[0].Session, 100m, 100m);
        for (var index = 1; index < prices.Count; index++)
        {
            var price = prices[index];
            if (events.TryGetValue(price.Session, out var action))
            {
                // Cash belongs to pre-event shares, including a simultaneous split.
                var distribution = grossShares * action.CashPerOldShare;
                grossShares = grossShares * action.NewSharesPerOldShare + distribution / price.RawClose;
                splitShares *= action.NewSharesPerOldShare;
            }
            output[index] = new(price.Session, splitShares * price.RawClose / initialClose * 100m,
                grossShares * price.RawClose / initialClose * 100m);
        }
        return output;
    }
}
