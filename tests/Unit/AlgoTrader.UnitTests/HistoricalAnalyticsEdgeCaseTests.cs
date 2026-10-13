using AlgoTrader.HistoricalIntelligence;
using NUnit.Framework;

namespace AlgoTrader.UnitTests;

public sealed class HistoricalAnalyticsEdgeCaseTests
{
    private static readonly DateTimeOffset Start = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Test]
    public void CalculateImpacts_SortsJoinsSessionsDeduplicatesHorizonsAndAppliesFactorModel()
    {
        var asset = new[]
        {
            Bar("AAA", 4, 118),
            Bar("AAA", 0, 100),
            Bar("AAA", 3, 115),
            Bar("AAA", 1, 105),
            Bar("AAA", 2, 110)
        };
        var benchmark = new[]
        {
            Bar("SPY", 4, 108),
            Bar("SPY", 2, 104),
            Bar("SPY", 0, 100),
            Bar("SPY", 3, 106),
            Bar("SPY", 1, 102)
        };
        var ev = Event(Start.AddDays(1).AddHours(1));

        var impacts = HistoricalAnalytics.CalculateImpacts(
            ev,
            asset,
            benchmark,
            [2, 1, 10, 1],
            alpha: 0.01,
            beta: 0.5);

        Assert.That(impacts.Select(item => item.HorizonBars), Is.EqualTo(new[] { 1, 2 }));
        Assert.That(impacts[0].From, Is.EqualTo(Start.AddDays(1)));
        Assert.That(impacts[0].To, Is.EqualTo(Start.AddDays(2)));
        Assert.That(impacts[0].AbnormalReturn,
            Is.EqualTo(110d / 105 - 1 - (0.01 + 0.5 * (104d / 102 - 1))).Within(1e-12));
    }

    [Test]
    public void CalculateImpacts_ReturnsEmptyWhenNoStrictlyPriorCommonSessionExists()
    {
        var ev = Event(Start);
        var asset = new[] { Bar("AAA", 1, 101), Bar("AAA", 2, 102) };
        var benchmark = new[] { Bar("SPY", 1, 101), Bar("SPY", 2, 102) };

        Assert.That(HistoricalAnalytics.CalculateImpacts(ev, asset, benchmark, [1]), Is.Empty);
        Assert.That(HistoricalAnalytics.CalculateImpacts(
            ev with { FirstKnownAt = Start.AddDays(1).AddHours(1) },
            asset,
            new[] { Bar("SPY", 3, 103), Bar("SPY", 4, 104) },
            [1]), Is.Empty);
    }

    [Test]
    public void CalculateImpacts_RejectsInvalidPricesAndFactorParameters()
    {
        var ev = Event(Start.AddDays(1));
        var good = new[] { Bar("AAA", 0, 100), Bar("AAA", 1, 101) };
        var benchmark = new[] { Bar("SPY", 0, 100), Bar("SPY", 1, 101) };

        Assert.Throws<ArgumentException>(() => HistoricalAnalytics.CalculateImpacts(ev, good, benchmark, []));
        Assert.Throws<ArgumentException>(() => HistoricalAnalytics.CalculateImpacts(ev, good, benchmark, [0]));
        Assert.Throws<ArgumentException>(() => HistoricalAnalytics.CalculateImpacts(ev, good, benchmark, [1], double.NaN));
        Assert.Throws<ArgumentException>(() => HistoricalAnalytics.CalculateImpacts(ev, good, benchmark, [1], beta: double.PositiveInfinity));
        Assert.Throws<ArgumentException>(() => HistoricalAnalytics.CalculateImpacts(
            ev,
            new[] { good[0], good[0] with { Close = 102 }, good[1] },
            benchmark,
            [1]));
        Assert.Throws<ArgumentException>(() => HistoricalAnalytics.CalculateImpacts(
            ev,
            new[] { good[0], good[1] with { Close = double.NaN } },
            benchmark,
            [1]));
        Assert.Throws<ArgumentException>(() => HistoricalAnalytics.CalculateImpacts(
            ev,
            good,
            new[] { benchmark[0], benchmark[1] with { Close = 0 } },
            [1]));
    }

    [Test]
    public void FindAnalogs_ExcludesBoundaryDatesAndCandidatesWithoutComparableContext()
    {
        var asOf = Start.AddDays(10);
        var target = new HistoricalContext("target", 2, 4, 15, 0.5, "normal");
        var candidates = new[]
        {
            Candidate("same-known", asOf, asOf.AddDays(-1), new HistoricalContext("same-known", 2, 4, 15, 0.5, "normal")),
            Candidate("same-event", asOf.AddDays(-1), asOf, new HistoricalContext("same-event", 2, 4, 15, 0.5, "normal")),
            Candidate("no-data", asOf.AddDays(-2), asOf.AddDays(-2), new HistoricalContext("no-data", null, null, null, null, null))
        };

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            HistoricalAnalytics.FindAnalogs(target, candidates, asOf, take: 0));
        Assert.That(HistoricalAnalytics.FindAnalogs(target, candidates, asOf), Is.Empty);
    }

    [Test]
    public void Forecast_UsesOnlyMatchingSymbolAndHorizonAndNormalizesWeights()
    {
        var matches = new[]
        {
            Match("e1", 0.2, 0.2),
            Match("e2", 0.3, 0.3),
            Match("e3", 0.5, 0.5),
            Match("wrong-symbol", 0.1, 0.9)
        };
        var impacts = new[]
        {
            Impact("e1", "AAA", 5, -0.10),
            Impact("e2", "AAA", 5, 0.02),
            Impact("e3", "AAA", 5, 0.20),
            Impact("wrong-symbol", "BBB", 5, 9),
            Impact("wrong-horizon", "AAA", 10, 9)
        };

        var forecast = HistoricalAnalytics.Forecast("aaa", 5, matches, impacts);

        Assert.That(forecast.SampleSize, Is.EqualTo(3));
        Assert.That(forecast.ConditionalMean, Is.EqualTo(0.086).Within(1e-12));
        Assert.That(forecast.P05, Is.EqualTo(-0.10));
        Assert.That(forecast.P50, Is.EqualTo(0.02));
        Assert.That(forecast.P95, Is.EqualTo(0.20));
        Assert.That(forecast.ConditionalStdDev, Is.GreaterThan(0));
    }

    [Test]
    public void Forecast_RejectsInsufficientMatchesAndNonpositiveWeights()
    {
        var three = new[] { Match("e1", 0, 0), Match("e2", 0, 0), Match("e3", 0, 0) };
        var impacts = new[] { Impact("e1", "AAA", 3, 0), Impact("e2", "AAA", 3, 1), Impact("e3", "AAA", 3, 2) };

        Assert.Throws<InvalidOperationException>(() =>
            HistoricalAnalytics.Forecast("AAA", 3, three[..2], impacts));
        Assert.Throws<InvalidOperationException>(() =>
            HistoricalAnalytics.Forecast("AAA", 3, three, impacts));
        Assert.Throws<InvalidOperationException>(() =>
            HistoricalAnalytics.Forecast("AAA", 3, three, new[] { impacts[0], impacts[1] }));
    }

    private static HistoricalBar Bar(string symbol, int day, double close) =>
        new(symbol, Start.AddDays(day), close);

    private static HistoricalEvent Event(DateTimeOffset known) =>
        new("event", "rates", "US", known.AddHours(-1), known, 0.5, null, "https://example.org/event", "Policy update");

    private static (HistoricalEvent Event, HistoricalContext Context) Candidate(
        string id,
        DateTimeOffset known,
        DateTimeOffset occurred,
        HistoricalContext context) =>
        (new HistoricalEvent(id, "rates", "US", occurred, known, 0.5, null, "https://example.org/" + id, id), context);

    private static AnalogMatch Match(string id, double distance, double weight) =>
        new(id, distance, weight, new HistoricalEvent(
            id, "rates", "US", Start, Start, 0.5, null, "https://example.org/" + id, id));

    private static EventImpact Impact(string id, string symbol, int horizon, double abnormal) =>
        new(id, symbol, horizon, abnormal, 0, abnormal, Start, Start.AddDays(horizon));
}
