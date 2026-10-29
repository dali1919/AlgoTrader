using AlgoTrader.Domain;
using AlgoTrader.Technical.ML;

namespace NativeProspective;

public static class ProspectiveRules
{
    public static void RequireIssueWindow(CalendarDay decision, CalendarDay entry, DateTimeOffset now)
    {
        if (decision.CloseUtc is null || entry.OpenUtc is null || now < decision.CloseUtc || now >= entry.OpenUtc)
        {
            throw new InvalidDataException("The atomic issue receipt must fall after decision close and strictly before next-session open.");
        }
    }

    public static double? Target(TechnicalMlSeries issued, TechnicalMlSeries outcome, CalendarDay[] expected, DateTimeOffset now)
    {
        if (expected.Length != 6 || expected.Any(day => day.CloseUtc is null || day.OpenUtc is null)
            || outcome.Symbol != issued.Symbol || outcome.Currency != issued.Currency
            || outcome.PriceConvention != issued.PriceConvention || outcome.PriceConvention != "SplitAdjustedOHLCNoDividends"
            || issued.Bars.Length == 0 || issued.Bars[^1].Session != expected[0].Date
            || !outcome.Bars.Take(issued.Bars.Length).SequenceEqual(issued.Bars))
        {
            throw new InvalidDataException("Outcome series changed the issued split-adjusted prefix or target contract.");
        }
        if (now < expected[^1].CloseUtc)
        {
            return null;
        }
        var future = outcome.Bars.Where(bar => bar.Session > expected[0].Date && bar.Session <= expected[^1].Date).ToArray();
        if (future.Length != 5 || !future.Select(bar => bar.Session).SequenceEqual(expected.Skip(1).Select(day => day.Date))
            || future.Any(bar => bar.AvailableAt > now))
        {
            throw new InvalidDataException("All five exact scheduled future sessions must be observed before scoring.");
        }
        var value = future[^1].Close / future[0].Open * .998 - 1;
        if (!double.IsFinite(value) || future.Any(bar => !double.IsFinite(bar.Open) || !double.IsFinite(bar.Close) || bar.Open <= 0 || bar.Close <= 0))
        {
            throw new InvalidDataException("Finite positive target prices are required.");
        }
        return value;
    }
}
