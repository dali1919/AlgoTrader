using AlgoTrader.Prediction;
using NUnit.Framework;

namespace AlgoTrader.UnitTests;

public sealed class ResearchPortfolioBacktesterEdgeCaseTests
{
    private static readonly DateTimeOffset Start = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Test]
    public void Run_RejectsInvalidSettingsAndFinancialInput()
    {
        var prices = Prices(3);
        Assert.Throws<ArgumentException>(() => ResearchPortfolioBacktester.Run([], []));
        Assert.Throws<ArgumentException>(() => ResearchPortfolioBacktester.Run(
            new[] { new MarketObservation("AAA", Start, double.NaN), new MarketObservation("AAA", Start.AddDays(1), 100) },
            []));
        Assert.Throws<ArgumentException>(() => ResearchPortfolioBacktester.Run(
            new[] { prices[0], prices[0] with { AdjustedClose = 101 }, prices[1] },
            []));
        Assert.Throws<ArgumentException>(() => ResearchPortfolioBacktester.Run(
            prices,
            [],
            new PortfolioSettings(InitialCash: 0)));
        Assert.Throws<ArgumentException>(() => ResearchPortfolioBacktester.Run(
            prices,
            [],
            new PortfolioSettings(FeeBps: 700, SlippageBps: 400)));
        Assert.Throws<ArgumentException>(() => ResearchPortfolioBacktester.Run(
            prices,
            [],
            new PortfolioSettings(ExitProbability: 0.3, ReentryProbability: 0.35)));
        Assert.Throws<ArgumentException>(() => ResearchPortfolioBacktester.Run(
            prices,
            [],
            new PortfolioSettings(MaximumWeight: 1.1)));
    }

    [Test]
    public void Run_RejectsUnknownDuplicateAndLookaheadForecasts()
    {
        var prices = Prices(3);
        var valid = Forecast("AAA", Start, 0.2);

        Assert.Throws<ArgumentException>(() => ResearchPortfolioBacktester.Run(
            prices,
            [valid with { Symbol = "UNKNOWN" }]));
        Assert.Throws<ArgumentException>(() => ResearchPortfolioBacktester.Run(
            prices,
            [valid with { Probability = double.NaN }]));
        Assert.Throws<ArgumentException>(() => ResearchPortfolioBacktester.Run(
            prices,
            [valid with { Probability = 1.01 }]));
        Assert.Throws<ArgumentException>(() => ResearchPortfolioBacktester.Run(
            prices,
            [valid with { ModelCutoff = Start.AddDays(1) }]));
        Assert.Throws<ArgumentException>(() => ResearchPortfolioBacktester.Run(
            prices,
            [valid, valid]));
    }

    [Test]
    public void Run_LeavesPortfolioInCashWithoutKnownForecastAndRespectsSignalAge()
    {
        var prices = Prices(4);
        var noSignal = ResearchPortfolioBacktester.Run(
            prices,
            [],
            new PortfolioSettings(InitialCash: 1000, FeeBps: 0, SlippageBps: 0, MaximumWeight: 1));
        var stale = ResearchPortfolioBacktester.Run(
            prices,
            [Forecast("AAA", Start.AddDays(-100), 0.1)],
            new PortfolioSettings(
                InitialCash: 1000,
                FeeBps: 0,
                SlippageBps: 0,
                MaximumSignalAgeDays: 10,
                MaximumWeight: 1));

        Assert.That(noSignal.RiskManaged.Fills, Is.Empty);
        Assert.That(noSignal.RiskManaged.TotalReturn, Is.Zero);
        Assert.That(stale.RiskManaged.Fills, Is.Empty);
        Assert.That(stale.RiskManaged.Curve.All(point => point.Cash == 1000), Is.True);
    }

    [Test]
    public void Run_MomentumWaitsForTwentyPriorPricesAndUsesOnlyEarlierClose()
    {
        var prices = Enumerable.Range(0, 22)
            .Select(index => new MarketObservation("AAA", Start.AddDays(index), 100 + index))
            .ToArray();

        var result = ResearchPortfolioBacktester.Run(
            prices,
            [],
            new PortfolioSettings(InitialCash: 1000, FeeBps: 0, SlippageBps: 0, MaximumWeight: 1));

        Assert.That(result.Momentum.Fills, Is.Not.Empty);
        Assert.That(result.Momentum.Fills[0].At, Is.EqualTo(Start.AddDays(20)));
        Assert.That(result.Momentum.Fills[0].Units, Is.GreaterThan(0));
        Assert.That(result.BuyAndHold.Fills[0].At, Is.EqualTo(Start));
    }

    private static MarketObservation[] Prices(int count) =>
        Enumerable.Range(0, count)
            .Select(index => new MarketObservation("AAA", Start.AddDays(index), 100 + index))
            .ToArray();

    private static WalkForwardPoint Forecast(string symbol, DateTimeOffset asOf, double probability) =>
        new("forecast", symbol, asOf, asOf, probability, 0.5, false, null, null, Array.Empty<string>());
}
