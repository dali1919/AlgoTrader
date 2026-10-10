using System;
using System.Linq;
using System.Threading.Tasks;
using AlgoTrader.HistoricalIntelligence;

namespace AlgoTrader.Historical.SmokeTests;

internal static class Program
{
    private static async Task<int> Main()
    {
        try
        {
            static void Check(bool condition, string message)
            {
                if (!condition)
                    throw new Exception(message);
            }

            var t = new DateTimeOffset(2024, 1, 1, 16, 0, 0, TimeSpan.Zero);
            var ev = new HistoricalEvent("rate-1", "rate_hike", "US", t.AddDays(2).AddHours(1), t.AddDays(2).AddHours(1), .7, .25, "https://example.org/test", "Illustrative test event");
            var a = Enumerable.Range(0, 10).Select(i => new HistoricalBar("STOCK", t.AddDays(i), 100 + i * 2)).ToArray();
            var b = Enumerable.Range(0, 10).Select(i => new HistoricalBar("BENCH", t.AddDays(i), 100 + i)).ToArray();

            var impacts = HistoricalAnalytics.CalculateImpacts(ev, a, b, new[] { 1, 3 });
            Check(impacts.Count == 2, "Expected two horizon impacts");
            Check(impacts[0].From == t.AddDays(2), "Must use last bar before first known time");
            Check(Math.Abs(impacts[0].ActualReturn - (106d / 104 - 1)) < 1e-10, "Incorrect return");

            var candidates = Enumerable.Range(0, 5).Select(i =>
            {
                var e = ev with { Id = "hist-" + i, OccurredAt = t.AddDays(-100 - i), FirstKnownAt = t.AddDays(-100 - i) };
                return (Event: e, Context: new HistoricalContext(e.Id, 2 + i * .1, 3, 15, .4, "normal"));
            }).ToArray();

            var target = new HistoricalContext("new", 2.1, 3, 15, .4, "normal");
            var matches = HistoricalAnalytics.FindAnalogs(target, candidates, t, 5);
            Check(matches.Count == 5, "Expected five analogs");
            Check(Math.Abs(matches.Sum(m => m.Weight) - 1) < 1e-10, "Weights must sum to one");

            var hist = matches.Select((m, i) => new EventImpact(m.EventId, "STOCK", 5, i * .01, 0, i * .01, t.AddDays(-100), t.AddDays(-95))).ToArray();
            var forecast = HistoricalAnalytics.Forecast("STOCK", 5, matches, hist);
            Check(forecast.SampleSize == 5 && forecast.P05 <= forecast.P50 && forecast.P50 <= forecast.P95, "Invalid forecast");

            Console.WriteLine("Historical intelligence smoke tests passed");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("ERROR: " + ex.Message);
            return 1;
        }
    }
}
