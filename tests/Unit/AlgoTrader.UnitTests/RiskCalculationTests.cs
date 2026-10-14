using AlgoTrader.Domain;
using AlgoTrader.Risk;

namespace AlgoTrader.UnitTests;

[TestFixture]
public sealed class RiskCalculationTests
{
    private static readonly DateTimeOffset Start = new(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Test]
    public void Calculate_AlignedPrices_UsesSampleVolatilityAndSymmetricCorrelation()
    {
        var result = RiskCalculator.Calculate([Series("A", [100, 110, 99, 108.9]), Series("B", [200, 220, 198, 217.8])], Start.AddDays(3), new(3, 252));

        Assert.That(result.HasPortfolio, Is.False);
        Assert.That(result.Correlations[0][1], Is.EqualTo(1).Within(1e-10));
        Assert.That(result.Correlations[1][0], Is.EqualTo(result.Correlations[0][1]));
        Assert.That(result.Metrics.Single(x => x.Name == "A.annualized-volatility").Value, Is.EqualTo(Math.Sqrt(0.0133333333333333 * 252)).Within(1e-10));
        Assert.That(result.Metrics.Single(x => x.Name == "A.price-stress").Value, Is.EqualTo(-0.2));
    }

    [Test]
    public void Calculate_ResultPayload_DeclaresExactReturnIntervalStartsAndCalculationPolicy()
    {
        var options = new RiskCalculationOptions(3, 252);
        var result = RiskCalculator.Calculate([Series("A", [100, 110, 99, 108.9])], Start.AddDays(3), options);

        using var payload = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result));

        Assert.That(payload.RootElement.TryGetProperty("IntervalStarts", out var starts), Is.True);
        Assert.That(starts.GetArrayLength(), Is.EqualTo(3));
        Assert.That(starts[0].GetDateTimeOffset(), Is.EqualTo(Start));
        Assert.That(payload.RootElement.GetProperty("Options").GetProperty("Calendar").GetString(), Is.EqualTo(options.Calendar));
        Assert.That(payload.RootElement.GetProperty("SampleCount").GetInt32(), Is.EqualTo(3));
    }

    [Test]
    public void Calculate_MissingSession_UsesIdenticalAdjacentIntervalsAndKeepsMatrixPositiveSemidefinite()
    {
        var first = Series("A", [100, 110, 99, 108.9, 100, 105]);
        var second = Series("B", [200, 210, 220, 200, 205, 220]);
        second = second with { Observations = second.Observations.Where((_, index) => index != 2).ToArray() };
        var third = Series("C", [50, 55, 58, 60, 57, 59]);

        var result = RiskCalculator.Calculate([first, second, third], Start.AddDays(5), new(3));

        Assert.That(result.Sessions, Is.EqualTo(new[] { Start.AddDays(1), Start.AddDays(4), Start.AddDays(5) }));
        Assert.That(result.Warnings, Does.Contain("unaligned-return-intervals-excluded"));
        var matrix = result.Correlations;
        var ab = matrix[0][1]!.Value;
        var ac = matrix[0][2]!.Value;
        var bc = matrix[1][2]!.Value;
        Assert.That(1 + 2 * ab * ac * bc - ab * ab - ac * ac - bc * bc, Is.GreaterThanOrEqualTo(-1e-10));
        Assert.That(matrix[0][1], Is.EqualTo(matrix[1][0]));
    }

    [Test]
    public void Calculate_FiniteExtremePrices_RejectsOverflowingVarianceInsteadOfReturningNonfiniteMetrics()
    {
        var series = Series("A", [1e-300, 100, 110]);

        Assert.Throws<ArgumentException>(() => RiskCalculator.Calculate([series], Start.AddDays(2), new(2)));
    }

    [Test]
    public void Calculate_ConstantSeries_DoesNotInventCorrelation()
    {
        var result = RiskCalculator.Calculate([Series("A", [100, 100, 100, 100])], Start.AddDays(3), new(3));

        Assert.That(result.Correlations[0][0], Is.Null);
        Assert.That(result.Metrics.Single(x => x.Name == "A.annualized-volatility").Value, Is.Zero);
        Assert.That(result.Warnings, Does.Contain("constant-series:A"));
    }

    [Test]
    public void Calculate_FutureDuplicateOrInsufficientBars_Rejects()
    {
        Assert.Throws<ArgumentException>(() => RiskCalculator.Calculate([Series("A", [100, 101, 102])], Start.AddDays(1), new(2)));
        Assert.Throws<ArgumentException>(() => RiskCalculator.Calculate([Series("A", [100, 101])], Start.AddDays(1), new(2)));
        var duplicate = Series("A", [100, 101, 102]);
        duplicate.Observations[1] = duplicate.Observations[0];
        Assert.Throws<ArgumentException>(() => RiskCalculator.Calculate([duplicate], Start.AddDays(2), new(2)));
    }

    private static RiskSeries Series(string symbol, double[] prices) => new(symbol, prices.Select((price, index) => new NativeMarketObservation($"{symbol}-{index}", symbol, "test", Start.AddDays(index), Start.AddDays(index), price, price, price, price, 1, "instrument", "catalog", "1d", "unadjusted", new string('A', 64))).ToArray());
}
