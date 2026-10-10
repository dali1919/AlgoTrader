using AlgoTrader.Trading;
using NUnit.Framework;

namespace AlgoTrader.UnitTests;

public sealed class TradingBacktestTests
{
    [Test]
    public void Backtester_Run_UsesOnlyPriorBarsAndFillsAtNextOpen()
    {
        var strategy = new RecordingStrategy(0.5);
        var bars = Bars((100, 100), (100, 100), (100, 100));

        var report = Backtester.Run(bars, strategy, new BacktestSettings(1000, 0, 0));

        Assert.That(strategy.HistoryCounts, Is.EqualTo(new[] { 1, 2 }));
        Assert.That(report.Trades, Has.Count.EqualTo(1));
        Assert.That(report.Trades[0].Date, Is.EqualTo(bars[1].Date));
        Assert.That(report.Trades[0].Price, Is.EqualTo(bars[1].Open));
        Assert.That(report.Trades[0].Side, Is.EqualTo("BUY"));
        Assert.That(report.EquityCurve, Has.Count.EqualTo(bars.Length));
    }

    [Test]
    public void Backtester_Run_IncludesTransactionCostsInEquity()
    {
        var report = Backtester.Run(
            Bars((100, 100), (100, 100), (100, 100)),
            new RecordingStrategy(1),
            new BacktestSettings(1000, CommissionBps: 10, SlippageBps: 0));

        Assert.That(report.Trades, Has.Count.EqualTo(1));
        Assert.That(report.Trades[0].Fee, Is.GreaterThan(0));
        Assert.That(report.FinalEquity, Is.LessThan(1000));
        Assert.That(report.FinalEquity, Is.EqualTo(report.EquityCurve[^1]).Within(1e-10));
    }

    [Test]
    public void Backtester_Run_RiskStopLiquidatesAfterDrawdownLimit()
    {
        var bars = Bars((100, 100), (100, 80), (80, 80));

        var report = Backtester.Run(
            bars,
            new RecordingStrategy(0.5),
            new BacktestSettings(1000, 0, 0),
            new RiskLimits(maxPositionFraction: 0.5, maxDrawdownStop: 0.09));

        Assert.That(report.Trades.Select(x => x.Side), Is.EqualTo(new[] { "BUY", "SELL" }));
        Assert.That(report.Trades[1].Date, Is.EqualTo(bars[2].Date));
        Assert.That(report.FinalEquity, Is.EqualTo(900).Within(1e-8));
    }

    [Test]
    public void Backtester_Run_RejectsOutOfOrderBars()
    {
        var bars = Bars((100, 100), (101, 101), (102, 102)).ToArray();
        bars[2] = bars[1] with { Date = bars[0].Date };

        Assert.Throws<ArgumentException>(() => Backtester.Run(bars, new RecordingStrategy(0.5)));
    }

    [Test]
    public void MovingAverageCross_ReturnsZeroUntilSlowWindowIsAvailable()
    {
        var strategy = new MovingAverageCross(fast: 2, slow: 4);

        var allocation = strategy.TargetAllocation(Bars((100, 100), (101, 101), (102, 102)));

        Assert.That(allocation, Is.EqualTo(0));
    }

    [Test]
    public void MultiAssetBacktester_Run_RejectsUnalignedSessions()
    {
        var datesA = Bars((100, 100), (101, 101), (102, 102));
        var datesB = datesA.Select(x => x with { Date = x.Date.AddDays(1) }).ToArray();
        var market = new Dictionary<string, IReadOnlyList<DailyBar>>
        {
            ["AAA"] = datesA,
            ["BBB"] = datesB
        };

        Assert.Throws<ArgumentException>(() => MultiAssetBacktester.Run(
            market,
            new PortfolioCoordinator(StrategyRegistry.BuiltIn()),
            new StrategyEngineSettings(new[] { new StrategyAllocation("momentum", 1) })));
    }

    [Test]
    public void MultiAssetBacktester_Run_EnforcesLongOnlyRiskCaps()
    {
        var market = new Dictionary<string, IReadOnlyList<DailyBar>>
        {
            ["AAA"] = TrendBars(100, 1),
            ["BBB"] = TrendBars(100, -0.5)
        };
        var coordinator = new PortfolioCoordinator(StrategyRegistry.BuiltIn());
        var report = MultiAssetBacktester.Run(
            market,
            coordinator,
            new StrategyEngineSettings(new[] { new StrategyAllocation("momentum", 1) }, MaxAssetWeight: 0.4, MaxGrossExposure: 0.6),
            new MultiAssetBacktestSettings(InitialCapital: 10000, CommissionBps: 0, SlippageBps: 0));

        Assert.That(report.EquityCurve, Has.Count.EqualTo(70));
        Assert.That(report.Trades, Is.Not.Empty);
        Assert.That(report.Trades.All(x => x.Quantity > 0), Is.True);
        Assert.That(report.Trades.All(x => x.Symbol == "AAA"), Is.True);
        Assert.That(report.FinalEquity, Is.GreaterThan(0));
    }

    private static IReadOnlyList<DailyBar> Bars(params (double Open, double Close)[] prices)
    {
        var start = new DateTime(2025, 1, 1);
        return prices.Select((x, i) => new DailyBar(
            start.AddDays(i),
            x.Open,
            Math.Max(x.Open, x.Close),
            Math.Min(x.Open, x.Close),
            x.Close,
            1000)).ToArray();
    }

    private static IReadOnlyList<DailyBar> TrendBars(double start, double step)
    {
        var firstDate = new DateTime(2025, 1, 1);
        return Enumerable.Range(0, 70).Select(i =>
        {
            var close = start + step * i;
            var open = close;
            return new DailyBar(firstDate.AddDays(i), open, close, close, close, 1000);
        }).ToArray();
    }

    private sealed class RecordingStrategy(double target) : IBarStrategy
    {
        public List<int> HistoryCounts { get; } = new();

        public double TargetAllocation(IReadOnlyList<DailyBar> history)
        {
            HistoryCounts.Add(history.Count);
            return target;
        }
    }
}