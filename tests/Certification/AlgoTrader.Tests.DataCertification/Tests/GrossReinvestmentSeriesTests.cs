using AlgoTrader.Domain;
using AlgoTrader.HostV6;

namespace AlgoTrader.Tests.DataCertification.Tests;

[TestFixture]
public sealed class GrossReinvestmentSeriesTests
{
    private static readonly DateOnly First = new(2020, 1, 2);

    [Test]
    public void Build_ForwardSplitAndDividend_PreservesWealthAndReinvestsGrossCash()
    {
        var prices = new[] { new GrossReturnPrice(First, 100m), new GrossReturnPrice(First.AddDays(1), 25m) };
        var actions = new[] { new GrossReturnAction(First.AddDays(1), 4m, 2m) };

        var result = GrossReinvestmentSeries.Build(prices, actions);

        Assert.That(result[1].SplitOnlyIndex, Is.EqualTo(100m));
        Assert.That(result[1].GrossReinvestmentIndex, Is.EqualTo(102m));
    }

    [Test]
    public void Build_ReverseSplit_PreservesWealth()
    {
        var prices = new[] { new GrossReturnPrice(First, 25m), new GrossReturnPrice(First.AddDays(1), 100m) };

        var result = GrossReinvestmentSeries.Build(prices, [new(First.AddDays(1), 0.25m, 0m)]);

        Assert.That(result[1].GrossReinvestmentIndex, Is.EqualTo(100m));
    }

    [Test]
    public void Build_TwoCashEvents_ReinvestsAccumulatedShares()
    {
        var prices = new[] { new GrossReturnPrice(First, 100m), new GrossReturnPrice(First.AddDays(1), 100m), new GrossReturnPrice(First.AddDays(2), 100m) };

        var result = GrossReinvestmentSeries.Build(prices, [new(First.AddDays(1), 1m, 10m), new(First.AddDays(2), 1m, 10m)]);

        Assert.That(result[2].GrossReinvestmentIndex, Is.EqualTo(121m));
        Assert.That(result[2].SplitOnlyIndex, Is.EqualTo(100m));
    }

    [TestCase(0)]
    [TestCase(-1)]
    public void Build_InvalidClose_RejectsSeries(int close)
    {
        var prices = new[] { new GrossReturnPrice(First, close), new GrossReturnPrice(First.AddDays(1), 1m) };

        Assert.Throws<InvalidDataException>(() => GrossReinvestmentSeries.Build(prices, []));
    }

    [Test]
    public void Build_DuplicateOrUnorderedSession_RejectsSeries()
    {
        Assert.Throws<InvalidDataException>(() => GrossReinvestmentSeries.Build([new(First, 1m), new(First, 2m)], []));
        Assert.Throws<InvalidDataException>(() => GrossReinvestmentSeries.Build([new(First.AddDays(1), 1m), new(First, 2m)], []));
    }

    [Test]
    public void Build_ActionOutsidePricedIntervalOrDuplicate_RejectsAction()
    {
        var prices = new[] { new GrossReturnPrice(First, 100m), new GrossReturnPrice(First.AddDays(1), 100m) };

        Assert.Throws<InvalidDataException>(() => GrossReinvestmentSeries.Build(prices, [new(First, 1m, 1m)]));
        Assert.Throws<InvalidDataException>(() => GrossReinvestmentSeries.Build(prices, [new(First.AddDays(2), 1m, 1m)]));
        Assert.Throws<InvalidDataException>(() => GrossReinvestmentSeries.Build(prices, [new(First.AddDays(1), 1m, 1m), new(First.AddDays(1), 1m, 1m)]));
    }

    [TestCase(0, 0)]
    [TestCase(-1, 0)]
    [TestCase(1, -1)]
    public void Build_InvalidActionUnits_RejectsAction(int ratio, int cash)
    {
        Assert.Throws<InvalidDataException>(() => GrossReinvestmentSeries.Build([new(First, 100m), new(First.AddDays(1), 100m)], [new(First.AddDays(1), ratio, cash)]));
    }

    [Test]
    public void Build_InsufficientPrices_RejectsWindow()
    {
        Assert.Throws<InvalidDataException>(() => GrossReinvestmentSeries.Build([], []));
    }
}
