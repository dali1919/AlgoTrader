using AlgoTrader.Trading;
using NUnit.Framework;

namespace AlgoTrader.UnitTests;

public sealed class TradingStateMachineTests
{
    private static readonly DateTimeOffset Start = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Test]
    public void Registry_BuiltInStrategiesAreDiscoverableAndCaseInsensitive()
    {
        var registry = StrategyRegistry.BuiltIn();

        Assert.That(registry.List().Select(x => x.Id), Is.EqualTo(new[] { "event-defensive", "momentum", "sma" }));
        Assert.That(registry.Create("MOMENTUM").Metadata.Id, Is.EqualTo("momentum"));
        Assert.Throws<KeyNotFoundException>(() => registry.Create("missing"));
    }

    [Test]
    public void Registry_RejectsInvalidAndDuplicateIdsWithoutCorruptingRegistry()
    {
        var registry = new StrategyRegistry();

        Assert.Throws<ArgumentException>(() => registry.Register(" ", () => new PortfolioSma()));
        Assert.Throws<ArgumentException>(() => registry.Register("custom", () => new PortfolioSma()));
        Assert.That(registry.List(), Is.Empty);

        registry.Register("custom", () => new TestStrategy("custom"));
        Assert.Throws<ArgumentException>(() => registry.Register("CUSTOM", () => new TestStrategy("CUSTOM")));
        Assert.That(registry.Create("custom").Metadata.Id, Is.EqualTo("custom"));
    }

    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(-0.01)]
    [TestCase(1.01)]
    public void StateMachine_RejectsRiskOutsideProbabilityRange(double risk)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new EventDrivenStateMachine().Advance("AAA", null, risk, Start));
    }

    [Test]
    public void StateMachine_TransitionsThroughDefensiveAndGradualReentry()
    {
        var machine = new EventDrivenStateMachine(exitThreshold: 0.7, reentryThreshold: 0.3, reentryStep: 0.25);

        var defensive = machine.Advance("AAA", null, 0.7, Start);
        Assert.That(defensive, Is.EqualTo(new PositionState("AAA", PositionPhase.Defensive, 0, Start)));

        var held = machine.Advance("AAA", defensive, 0.31, Start.AddDays(1));
        Assert.That(held.Phase, Is.EqualTo(PositionPhase.Defensive));
        Assert.That(held.TargetExposure, Is.Zero);

        var firstEntry = machine.Advance("AAA", held, 0.3, Start.AddDays(2));
        Assert.That(firstEntry, Is.EqualTo(new PositionState("AAA", PositionPhase.Reentry, 0.25, Start.AddDays(2))));

        var secondEntry = machine.Advance("AAA", firstEntry, 0.2, Start.AddDays(3));
        Assert.That(secondEntry, Is.EqualTo(new PositionState("AAA", PositionPhase.Reentry, 0.5, Start.AddDays(3))));

        var invested = machine.Advance("AAA", secondEntry with { TargetExposure = 0.75 }, 0.1, Start.AddDays(4));
        Assert.That(invested.Phase, Is.EqualTo(PositionPhase.Invested));
        Assert.That(invested.TargetExposure, Is.EqualTo(1));
    }

    [Test]
    public void StateMachine_RejectsNonChronologicalUpdatesAndInvalidThresholds()
    {
        var machine = new EventDrivenStateMachine();
        var state = machine.Advance("AAA", null, 0.1, Start);

        Assert.Throws<ArgumentException>(() => machine.Advance("AAA", state, 0.1, Start));
        Assert.Throws<ArgumentException>(() => new EventDrivenStateMachine(0.3, 0.7, 0.25).Advance("AAA", null, 0.1, Start));
    }

    private sealed class TestStrategy(string id) : IPortfolioStrategy
    {
        public StrategyMetadata Metadata => new(id, "Test", "1.0", 1);
        public StrategyDecision Evaluate(StrategySnapshot snapshot) => new(id, Array.Empty<StrategySignal>());
    }
}
