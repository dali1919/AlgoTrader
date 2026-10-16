using AlgoTrader.Domain;

namespace AlgoTrader.MarketData;

internal sealed class TradingCalendarKnowledge
{
    private readonly Dictionary<DateOnly, (CalendarDay Day, string Version)> _days = [];

    public TradingCalendarKnowledge(IReadOnlyList<TradingCalendarSnapshot> newestFirst, DateOnly from, DateOnly to)
    {
        foreach (var snapshot in newestFirst)
        {
            foreach (var day in snapshot.Days.Where(day => day.Date >= from && day.Date <= to))
            {
                // Newer immutable versions supersede older knowledge only on their declared days.
                _days.TryAdd(day.Date, (day, snapshot.Id));
            }
        }
    }

    public HashSet<DateOnly> KnownDates => _days.Keys.ToHashSet();

    public HashSet<DateOnly> CompletedSessions(DateTimeOffset now) => _days.Values
        .Where(value => value.Day.CloseUtc is { } close && close <= now)
        .Select(value => value.Day.Date).ToHashSet();

    public string? RejectionReason(DateOnly date, DateTimeOffset now)
    {
        return _days.TryGetValue(date, out var value) &&
            (value.Day.CloseUtc is null || value.Day.CloseUtc > now)
                ? "OutsideReferenceSession:" + value.Version
                : null;
    }
}
