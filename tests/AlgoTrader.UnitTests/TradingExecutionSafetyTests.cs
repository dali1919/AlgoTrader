using AlgoTrader.Trading;
using NUnit.Framework;

namespace AlgoTrader.UnitTests;

public sealed class TradingExecutionSafetyTests
{
    [Test]
    public async Task PaperBroker_SubmitAsync_EnforcesCashAndDoesNotShortSell()
    {
        var broker = new PaperTradingBroker(100, _ => 10);

        Assert.ThrowsAsync<InvalidOperationException>(() => broker.SubmitAsync(new BrokerOrder("too-large", "AAA", "BUY", 11)));
        await broker.SubmitAsync(new BrokerOrder("buy", "AAA", "BUY", 5));
        Assert.ThrowsAsync<InvalidOperationException>(() => broker.SubmitAsync(new BrokerOrder("oversell", "AAA", "SELL", 6)));

        Assert.That(broker.Cash, Is.EqualTo(50).Within(1e-12));
        Assert.That(broker.Positions["AAA"], Is.EqualTo(5));
    }

    [Test]
    public async Task PaperBroker_SubmitAsync_IsIdempotentByClientOrderId()
    {
        var broker = new PaperTradingBroker(100, _ => 10);
        var first = await broker.SubmitAsync(new BrokerOrder("same-id", "AAA", "BUY", 2));

        var replay = await broker.SubmitAsync(new BrokerOrder("same-id", "BBB", "BUY", 9));

        Assert.That(replay, Is.SameAs(first));
        Assert.That(broker.Cash, Is.EqualTo(80).Within(1e-12));
        Assert.That(broker.Positions.ContainsKey("BBB"), Is.False);
    }

    [Test]
    public void PaperBroker_SubmitAsync_RejectsUnreachedLimit()
    {
        var broker = new PaperTradingBroker(100, _ => 101);

        Assert.ThrowsAsync<InvalidOperationException>(() => broker.SubmitAsync(new BrokerOrder("limit", "AAA", "BUY", 1, LimitPrice: 100)));
    }

    [Test]
    public void PaperBroker_SubmitAsync_RejectsInvalidQuoteAndOrder()
    {
        var invalidQuote = new PaperTradingBroker(100, _ => double.NaN);
        var broker = new PaperTradingBroker(100, _ => 10);

        Assert.ThrowsAsync<InvalidOperationException>(() => invalidQuote.SubmitAsync(new BrokerOrder("quote", "AAA", "BUY", 1)));
        Assert.ThrowsAsync<ArgumentException>(() => broker.SubmitAsync(new BrokerOrder("bad-side", "AAA", "SHORT", 1)));
    }

    [Test]
    public void PaperBroker_SubmitAsync_ObservesCancellation()
    {
        var broker = new PaperTradingBroker(100, _ => 10);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.ThrowsAsync<OperationCanceledException>(() => broker.SubmitAsync(
            new BrokerOrder("cancelled", "AAA", "BUY", 1),
            cancellation.Token));
        Assert.That(broker.Cash, Is.EqualTo(100));
    }

    [Test]
    public void Coordinator_Evaluate_EnforcesAssetAndGrossExposureCaps()
    {
        var registry = new StrategyRegistry();
        registry.Register("test", () => new FixedPortfolioStrategy("test", new[]
        {
            new StrategySignal("AAA", 0.7, "test"),
            new StrategySignal("BBB", 0.3, "test")
        }));
        var coordinator = new PortfolioCoordinator(registry);
        var date = new DateTime(2025, 1, 1);
        var history = new Dictionary<string, IReadOnlyList<DailyBar>>
        {
            ["AAA"] = new[] { new DailyBar(date, 100, 100, 100, 100, 1) },
            ["BBB"] = new[] { new DailyBar(date, 100, 100, 100, 100, 1) }
        };

        var decision = coordinator.Evaluate(
            new StrategySnapshot(date, history),
            new StrategyEngineSettings(new[] { new StrategyAllocation("test", 1) }, MaxAssetWeight: 0.5, MaxGrossExposure: 0.6));

        Assert.That(decision.Targets["AAA"] + decision.Targets["BBB"], Is.EqualTo(0.6).Within(1e-12));
        Assert.That(decision.Targets["AAA"], Is.LessThanOrEqualTo(0.5));
        Assert.That(decision.CashWeight, Is.EqualTo(0.4).Within(1e-12));
    }

    [Test]
    public void Coordinator_Evaluate_RejectsFutureDatedHistory()
    {
        var registry = StrategyRegistry.BuiltIn();
        var coordinator = new PortfolioCoordinator(registry);
        var asOf = new DateTime(2025, 1, 1);
        var futureBar = new DailyBar(asOf.AddDays(1), 100, 100, 100, 100, 1);
        var history = new Dictionary<string, IReadOnlyList<DailyBar>>
        {
            ["AAA"] = new[] { futureBar }
        };

        Assert.Throws<ArgumentException>(() => coordinator.Evaluate(
            new StrategySnapshot(asOf, history),
            new StrategyEngineSettings(new[] { new StrategyAllocation("momentum", 1) })));
    }

    [Test]
    public void Coordinator_Evaluate_RejectsDuplicateStrategyAllocations()
    {
        var coordinator = new PortfolioCoordinator(StrategyRegistry.BuiltIn());
        var date = new DateTime(2025, 1, 1);

        Assert.Throws<ArgumentException>(() => coordinator.Evaluate(
            new StrategySnapshot(date, new Dictionary<string, IReadOnlyList<DailyBar>>()),
            new StrategyEngineSettings(new[]
            {
                new StrategyAllocation("momentum", 0.5),
                new StrategyAllocation("MOMENTUM", 0.5)
            })));
    }

    private sealed class FixedPortfolioStrategy(string id, IReadOnlyList<StrategySignal> signals) : IPortfolioStrategy
    {
        public StrategyMetadata Metadata => new(id, "Test strategy", "1.0", 1);

        public StrategyDecision Evaluate(StrategySnapshot snapshot) => new(id, signals);
    }
}
