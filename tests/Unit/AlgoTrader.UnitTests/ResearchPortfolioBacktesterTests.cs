using AlgoTrader.Prediction;
using NUnit.Framework;

namespace AlgoTrader.UnitTests;

public sealed class ResearchPortfolioBacktesterTests
{
    [Test]
    public void Run_DoesNotUseForecastOnItsAsOfDate()
    {
        var first = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var observations = Enumerable.Range(0, 3)
            .SelectMany(i => new[]
            {
                new MarketObservation("AAA", first.AddDays(i), 100),
            })
            .ToArray();
        var forecasts = new[]
        {
            Forecast("before-start", first.AddDays(-1), 0.2),
            Forecast("same-day-exit", first.AddDays(1), 0.9)
        };

        var result = ResearchPortfolioBacktester.Run(
            observations,
            forecasts,
            new PortfolioSettings(InitialCash: 1000, FeeBps: 0, SlippageBps: 0, MaximumWeight: 1));

        Assert.That(result.RiskManaged.Fills, Has.Length.EqualTo(2));
        Assert.That(result.RiskManaged.Fills[0].At, Is.EqualTo(first));
        Assert.That(result.RiskManaged.Fills[0].Units, Is.GreaterThan(0));
        Assert.That(result.RiskManaged.Fills[1].At, Is.EqualTo(first.AddDays(2)));
        Assert.That(result.RiskManaged.Fills[1].Units, Is.LessThan(0));
    }

    [Test]
    public void Run_UsesOnlyCommonSessionsAndRejectsMissingPrices()
    {
        var first = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var observations = new[]
        {
            new MarketObservation("AAA", first, 100),
            new MarketObservation("AAA", first.AddDays(1), 101),
            new MarketObservation("BBB", first, 100),
            new MarketObservation("BBB", first.AddDays(2), 102)
        };

        Assert.Throws<ArgumentException>(() => ResearchPortfolioBacktester.Run(observations, Array.Empty<WalkForwardPoint>()));
    }

    [Test]
    public void Run_RejectsDuplicatePricesForSymbolAndTimestamp()
    {
        var first = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var observations = new[]
        {
            new MarketObservation("AAA", first, 100),
            new MarketObservation("AAA", first, 101),
            new MarketObservation("AAA", first.AddDays(1), 102)
        };

        Assert.Throws<ArgumentException>(() => ResearchPortfolioBacktester.Run(observations, Array.Empty<WalkForwardPoint>()));
    }

    private static WalkForwardPoint Forecast(string id, DateTimeOffset asOf, double probability) =>
        new(id, "AAA", asOf, asOf, probability, 0.5, false, null, null, Array.Empty<string>());
}