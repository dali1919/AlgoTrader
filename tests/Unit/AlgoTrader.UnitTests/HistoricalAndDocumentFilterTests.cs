using AlgoTrader.Application;
using AlgoTrader.Domain;
using AlgoTrader.HistoricalIntelligence;
using NUnit.Framework;

namespace AlgoTrader.UnitTests;

public sealed class HistoricalAndDocumentFilterTests
{
    [Test]
    public void CalculateImpacts_UsesLastBarStrictlyBeforeFirstKnownTime()
    {
        var start = new DateTimeOffset(2025, 1, 1, 16, 0, 0, TimeSpan.Zero);
        var known = start.AddDays(2).AddHours(1);
        var item = Event(known);
        var asset = Enumerable.Range(0, 5).Select(i => new HistoricalBar("AAA", start.AddDays(i), 100 + 2 * i)).ToArray();
        var benchmark = Enumerable.Range(0, 5).Select(i => new HistoricalBar("SPY", start.AddDays(i), 100 + i)).ToArray();

        var impacts = HistoricalAnalytics.CalculateImpacts(item, asset, benchmark, new[] { 1, 2 });

        Assert.That(impacts, Has.Count.EqualTo(2));
        Assert.That(impacts[0].From, Is.EqualTo(start.AddDays(2)));
        Assert.That(impacts[0].ActualReturn, Is.EqualTo(106d / 104 - 1).Within(1e-12));
        Assert.That(impacts[0].AbnormalReturn, Is.EqualTo(impacts[0].ActualReturn - impacts[0].BenchmarkReturn).Within(1e-12));
    }

    [Test]
    public void CalculateImpacts_RejectsInvalidHorizons()
    {
        var start = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Throws<ArgumentException>(() => HistoricalAnalytics.CalculateImpacts(
            Event(start.AddDays(1)),
            new[] { new HistoricalBar("AAA", start, 100) },
            new[] { new HistoricalBar("SPY", start, 100) },
            new[] { 0 }));
    }

    [Test]
    public void FindAnalogs_ExcludesFutureEventsAndNormalizesWeights()
    {
        var asOf = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var target = new HistoricalContext("target", 2, 3, 15, 0.4, "normal");
        var candidates = Enumerable.Range(0, 5).Select(i =>
        {
            var date = asOf.AddDays(-10 - i);
            var item = new HistoricalEvent("event-" + i, "rate", "US", date, date, 0.7, 0.1, "https://example.org", "test");
            return (item, new HistoricalContext(item.Id, 2 + i * 0.1, 3, 15, 0.4, "normal"));
        }).Append((
            new HistoricalEvent("future", "rate", "US", asOf.AddDays(1), asOf.AddDays(1), 0.7, null, "https://example.org", "future"),
            new HistoricalContext("future", 2, 3, 15, 0.4, "normal"))).ToArray();

        var matches = HistoricalAnalytics.FindAnalogs(target, candidates, asOf, take: 10);

        Assert.That(matches, Has.Count.EqualTo(5));
        Assert.That(matches.Sum(x => x.Weight), Is.EqualTo(1).Within(1e-12));
        Assert.That(matches.All(x => x.EventId != "future" && x.EventId != "target"), Is.True);
    }

    [Test]
    public void Forecast_RequiresAtLeastThreeObservedAnalogs()
    {
        Assert.Throws<InvalidOperationException>(() => HistoricalAnalytics.Forecast(
            "AAA",
            5,
            new[] { new AnalogMatch("a", 0, 1, Event(DateTimeOffset.UtcNow)) },
            new[] { new EventImpact("a", "AAA", 5, 0.1, 0, 0.1, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow) }));
    }

    [Test]
    public void DocumentPreFilter_AcceptsRelevantTextCleansHtmlAndHashesOriginalContent()
    {
        var options = new DocumentFilterOptions
        {
            ExplorationPercent = 0,
            MinimumCharacters = 5,
            MaximumCharacters = 100,
            MinimumRelevantTerms = 2,
            RelevantTerms = new[] { "inflation", "interest rate", "inflation" }
        };
        var content = "<p>Inflation rose.</p> Interest rate increased.";
        var doc = new SourceDocument("id", "macro", "Monthly report", "https://example.org/news", content, DateTimeOffset.UtcNow, "");

        var result = new DocumentPreFilter(options).Evaluate(doc);

        Assert.That(result.Accepted, Is.True);
        Assert.That(result.Reason, Is.EqualTo("accepted"));
        Assert.That(result.Prepared!.Text, Is.EqualTo("Inflation rose. Interest rate increased."));
        Assert.That(result.Prepared.Sha256, Is.Not.Empty);
    }

    [Test]
    public void DocumentPreFilter_RejectsNonHttpsAndIrrelevantContent()
    {
        var filter = new DocumentPreFilter(new DocumentFilterOptions
        {
            ExplorationPercent = 0,
            MinimumCharacters = 5,
            MinimumRelevantTerms = 1,
            RelevantTerms = new[] { "bond" }
        });
        var source = new SourceDocument("id", "macro", "Football", "http://example.org/news", "A sufficiently long article", DateTimeOffset.UtcNow, "");

        Assert.That(filter.Evaluate(source).Reason, Is.EqualTo("invalid-url"));

        var https = source with { Url = "https://example.org/news" };
        Assert.That(filter.Evaluate(https).Reason, Is.EqualTo("not-financially-relevant"));
    }

    private static HistoricalEvent Event(DateTimeOffset firstKnown) =>
        new("event", "rate_hike", "US", firstKnown.AddHours(-1), firstKnown, 0.7, 0.25, "https://example.org", "Test event");
}