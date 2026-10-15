using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;

namespace AlgoTrader.IntegrationTests;

public sealed class MarketCoverageEvaluatorTests
{
    private static readonly DateOnly Start = new(2026, 10, 1);
    private static readonly DateOnly End = new(2026, 10, 5);

    [Test]
    public void Evaluate_FindsMissingPeerSessionAndReportsCoverageRatio()
    {
        var assets = new[]
        {
            Asset("SPY"),
            Asset("QQQ")
        };
        var sessions = new Dictionary<string, HashSet<DateOnly>>(StringComparer.OrdinalIgnoreCase)
        {
            ["SPY"] = [new(2026, 10, 1), new(2026, 10, 2), new(2026, 10, 5)],
            ["QQQ"] = [new(2026, 10, 1), new(2026, 10, 5)]
        };
        var boundaries = new Dictionary<string, MarketBarCoverage>(StringComparer.OrdinalIgnoreCase)
        {
            ["SPY"] = new("SPY", Start, End),
            ["QQQ"] = new("QQQ", Start, End)
        };

        var result = MarketCoverageEvaluator.Evaluate(assets, sessions, boundaries, Start, End);

        var qqq = result.Single(item => item.Symbol == "QQQ");
        Assert.That(qqq.IsComplete, Is.False);
        Assert.That(qqq.MissingSessions, Is.EqualTo(new[] { new DateOnly(2026, 10, 2) }));
        Assert.That(qqq.CoverageRatio, Is.EqualTo(2d / 3d).Within(0.0001));
    }

    [Test]
    public void Evaluate_OneSymbolCannotClaimVerifiedCalendarCoverage()
    {
        var assets = new[] { Asset("SPY") };
        var sessions = new Dictionary<string, HashSet<DateOnly>>(StringComparer.OrdinalIgnoreCase)
        {
            ["SPY"] = [new(2026, 10, 1), new(2026, 10, 2), new(2026, 10, 5)]
        };
        var boundaries = new Dictionary<string, MarketBarCoverage>
        {
            ["SPY"] = new("SPY", Start, End)
        };

        var result = MarketCoverageEvaluator.Evaluate(assets, sessions, boundaries, Start, End);

        Assert.That(result.Single().HasReferenceCalendar, Is.False);
        Assert.That(result.Single().IsComplete, Is.False);
        Assert.That(result.Single().Warnings, Does.Contain(
            "No peer symbol shares this calendar; internal missing sessions cannot be verified."));
    }


    [Test]
    public void Evaluate_UsesConfiguredHistoryStartAndSeparatesCalendarGroups()
    {
        var assets = new[]
        {
            Asset("SPY") with { HistoryAvailableFrom = new DateOnly(2026, 10, 4) },
            Asset("QQQ"),
            Asset("EURO", "EU_EQUITY")
        };
        var sessions = new Dictionary<string, HashSet<DateOnly>>(StringComparer.OrdinalIgnoreCase)
        {
            ["SPY"] = [new(2026, 10, 5)],
            ["QQQ"] = [new(2026, 10, 1), new(2026, 10, 2), new(2026, 10, 5)],
            ["EURO"] = [new(2026, 10, 2)]
        };
        var boundaries = new Dictionary<string, MarketBarCoverage>
        {
            ["SPY"] = new("SPY", new DateOnly(2026, 10, 5), End),
            ["QQQ"] = new("QQQ", Start, End),
            ["EURO"] = new("EURO", new DateOnly(2026, 10, 2), End)
        };

        var result = MarketCoverageEvaluator.Evaluate(assets, sessions, boundaries, Start, End);

        Assert.That(result.Select(item => item.Symbol), Is.EqualTo(new[] { "EURO", "QQQ", "SPY" }));
        var spy = result.Single(item => item.Symbol == "SPY");
        Assert.That(spy.RequestedFrom, Is.EqualTo(new DateOnly(2026, 10, 4)));
        Assert.That(spy.ExpectedSessions, Is.EqualTo(1));
        Assert.That(spy.IsComplete, Is.False);
        Assert.That(result.Single(item => item.Symbol == "EURO").HasReferenceCalendar, Is.False);
    }

    [Test]
    public void Evaluate_ReportsMissingBarsAndEmptyExpectedCalendarWithoutClaimingCoverage()
    {
        var assets = new[] { Asset("SPY"), Asset("QQQ") };
        var sessions = new Dictionary<string, HashSet<DateOnly>>(StringComparer.OrdinalIgnoreCase)
        {
            ["QQQ"] = [new(2026, 10, 2), new(2026, 10, 5)]
        };

        var result = MarketCoverageEvaluator.Evaluate(
            assets,
            sessions,
            new Dictionary<string, MarketBarCoverage>(),
            Start,
            End);
        var spy = result.Single(item => item.Symbol == "SPY");

        Assert.That(spy.ExpectedSessions, Is.EqualTo(2));
        Assert.That(spy.ObservedSessions, Is.Zero);
        Assert.That(spy.CoverageRatio, Is.Zero);
        Assert.That(spy.IsComplete, Is.False);
        Assert.That(spy.Warnings, Does.Contain("No market bars are stored for this symbol."));
        Assert.That(spy.Warnings, Does.Contain("Missing 2 peer-calendar sessions."));

        var empty = MarketCoverageEvaluator.Evaluate(
            assets,
            new Dictionary<string, HashSet<DateOnly>>(),
            new Dictionary<string, MarketBarCoverage>(),
            Start,
            End);
        Assert.That(empty.All(item => item.ExpectedSessions == 0 && item.CoverageRatio == 0 && !item.IsComplete), Is.True);
        Assert.That(empty.All(item => item.Warnings.Contains("No observed calendar sessions are available in the requested range.")), Is.True);
    }

    [Test]
    public void Evaluate_RejectsInvertedDateWindowAndFlagsLateInitialHistory()
    {
        Assert.Throws<ArgumentException>(() => MarketCoverageEvaluator.Evaluate(
            Array.Empty<MarketDataAsset>(),
            new Dictionary<string, HashSet<DateOnly>>(),
            new Dictionary<string, MarketBarCoverage>(),
            End,
            Start));

        var lateDate = Start.AddDays(9);
        var result = MarketCoverageEvaluator.Evaluate(
            new[] { Asset("SPY"), Asset("QQQ") },
            new Dictionary<string, HashSet<DateOnly>>(StringComparer.OrdinalIgnoreCase)
            {
                ["SPY"] = [lateDate],
                ["QQQ"] = [lateDate]
            },
            new Dictionary<string, MarketBarCoverage>
            {
                ["SPY"] = new("SPY", lateDate, lateDate),
                ["QQQ"] = new("QQQ", lateDate, lateDate)
            },
            Start,
            lateDate.AddDays(1));

        var spy = result.Single(item => item.Symbol == "SPY");
        Assert.That(spy.IsComplete, Is.False);
        Assert.That(spy.Warnings, Does.Contain("Stored history begins more than seven calendar days after the requested start."));
    }

    private static MarketDataAsset Asset(string id, string calendar = "US_ETF") =>
        new(id, id, "USD", "US", "ETF", new Dictionary<string, string>(), calendar);
}
