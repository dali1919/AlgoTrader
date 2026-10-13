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
        Assert.That(result.Single().IsComplete, Is.True);
        Assert.That(result.Single().Warnings, Does.Contain(
            "No peer symbol shares this calendar; internal missing sessions cannot be verified."));
    }

    private static MarketDataAsset Asset(string id) =>
        new(id, id, "USD", "US", "ETF", new Dictionary<string, string>(), "US_ETF");
}
