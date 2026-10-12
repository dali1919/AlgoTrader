using AlgoTrader.Quant;
using NUnit.Framework;

namespace AlgoTrader.UnitTests;

public sealed class QuantRegressionAndStatisticsTests
{
    [Test]
    public void CapmFit_RecoversLinearMarketExposure()
    {
        var market = new[] { -0.03, -0.01, 0.0, 0.02, 0.04 };
        var asset = market.Select(value => 0.001 + 1.5 * value).ToArray();

        var result = Capm.Fit(asset, market, annualRiskFreeRate: 0.04, periodsPerYear: 252);

        Assert.That(result.Beta, Is.EqualTo(1.5).Within(1e-12));
        Assert.That(result.Alpha, Is.EqualTo(0.001).Within(1e-12));
        Assert.That(result.RSquared, Is.EqualTo(1).Within(1e-12));
        Assert.That(result.ExpectedAnnualReturn, Is.EqualTo(0.04 + 1.5 * (market.Average() * 252 - 0.04)).Within(1e-12));
    }

    [Test]
    public void CapmFit_RejectsInvalidFrequencyAndZeroVarianceMarket()
    {
        var market = new[] { -0.01, 0.01, 0.02 };

        Assert.Throws<ArgumentOutOfRangeException>(() => Capm.Fit(market, market, 0.02, periodsPerYear: 0));
        Assert.Throws<ArgumentException>(() => Capm.Fit(market, new[] { 0.01, 0.01, 0.01 }, 0.02));
        Assert.Throws<ArgumentException>(() => Capm.Fit(new[] { 0.01 }, new[] { 0.01 }, 0.02));
    }

    [Test]
    public void EventStudyEvaluate_ComputesAbnormalReturnsAndUsesZeroForConstantWindowTStatistic()
    {
        var result = EventStudy.Evaluate(
            new[] { 0.02, 0.03, 0.04 },
            new[] { 0.01, 0.02, 0.03 },
            alpha: 0.01,
            beta: 1);

        Assert.That(result.AbnormalReturns, Is.EqualTo(new[] { 0, 0, 0 }));
        Assert.That(result.CumulativeAbnormalReturn, Is.EqualTo(0).Within(1e-12));
        Assert.That(result.MeanAbnormalReturn, Is.EqualTo(0).Within(1e-12));
        Assert.That(result.TStatistic, Is.Zero);
    }

    [Test]
    public void EventStudyEvaluate_RejectsUnalignedAndTooShortEventWindows()
    {
        Assert.Throws<ArgumentException>(() => EventStudy.Evaluate(new[] { 0.01 }, new[] { 0.01 }));
        Assert.Throws<ArgumentException>(() => EventStudy.Evaluate(new[] { 0.01, 0.02 }, new[] { 0.01 }));
    }

    [Test]
    public void StatisticsMeanAndVariance_ReturnExpectedValuesAndRejectEmptyOrSingleSamples()
    {
        Assert.That(Statistics.Mean(new[] { 1.0, 2.0, 3.0 }), Is.EqualTo(2));
        Assert.That(Statistics.Variance(new[] { 1.0, 2.0, 3.0 }), Is.EqualTo(1).Within(1e-12));
        Assert.Throws<ArgumentException>(() => Statistics.Mean(Array.Empty<double>()));
        Assert.Throws<ArgumentException>(() => Statistics.Variance(new[] { 1.0 }));
    }

    [Test]
    public void StatisticsCovariance_UsesSampleDenominatorAndValidatesAlignment()
    {
        Assert.That(Statistics.Covariance(new[] { 1.0, 2.0, 3.0 }, new[] { 2.0, 4.0, 6.0 }), Is.EqualTo(2).Within(1e-12));
        Assert.Throws<ArgumentException>(() => Statistics.Covariance(new[] { 1.0 }, new[] { 1.0 }));
        Assert.Throws<ArgumentException>(() => Statistics.Covariance(new[] { 1.0, 2.0 }, new[] { 1.0 }));
    }

    [Test]
    public void CovarianceMatrix_ProducesSymmetricMatrixWithDiagonalRidgeAndRejectsMisalignment()
    {
        var matrix = Statistics.CovarianceMatrix(new[]
        {
            new[] { 1.0, 2.0, 4.0 },
            new[] { 2.0, 1.0, 3.0 }
        }, ridge: 0.01);

        Assert.That(matrix[0, 0], Is.EqualTo(7.0 / 3 + 0.01).Within(1e-12));
        Assert.That(matrix[0, 1], Is.EqualTo(matrix[1, 0]).Within(1e-12));
        Assert.Throws<ArgumentException>(() => Statistics.CovarianceMatrix(Array.Empty<double[]>()));
        Assert.Throws<ArgumentException>(() => Statistics.CovarianceMatrix(new[] { new[] { 1.0 }, new[] { 1.0, 2.0 } }));
    }

    [Test]
    public void SimpleReturns_ValidatesPricesAndCalculatesAdjacentReturns()
    {
        var returns = Statistics.SimpleReturns(new[] { 100.0, 110.0, 99.0 });

        Assert.That(returns, Is.EqualTo(new[] { 0.1, -0.1 }).Within(1e-12));
        Assert.Throws<ArgumentException>(() => Statistics.SimpleReturns(new[] { 100.0 }));
        Assert.Throws<ArgumentException>(() => Statistics.SimpleReturns(new[] { 100.0, 0.0 }));
        Assert.Throws<ArgumentException>(() => Statistics.SimpleReturns(new[] { 100.0, double.PositiveInfinity }));
    }

    [Test]
    public void MaxDrawdown_TracksPeakToTroughAndRequiresPositiveEquity()
    {
        Assert.That(Statistics.MaxDrawdown(new[] { 100.0, 120.0, 90.0, 110.0 }), Is.EqualTo(0.25).Within(1e-12));
        Assert.That(Statistics.MaxDrawdown(Array.Empty<double>()), Is.Zero);
        Assert.Throws<ArgumentException>(() => Statistics.MaxDrawdown(new[] { 100.0, 0.0 }));
    }

    [Test]
    public void Sharpe_ReturnsZeroForShortOrConstantSeriesAndAnnualizesVariableReturns()
    {
        Assert.That(Statistics.Sharpe(new[] { 0.01 }), Is.Zero);
        Assert.That(Statistics.Sharpe(new[] { 0.01, 0.01, 0.01 }), Is.Zero);
        Assert.That(Statistics.Sharpe(new[] { 0.02, 0.04 }, riskFreePerPeriod: 0.01, periodsPerYear: 1), Is.EqualTo(Math.Sqrt(2)).Within(1e-12));
    }

    [Test]
    public void RiskAnalyticsEvaluate_ClampsNonLossVaRAndCvarAtZero()
    {
        var report = RiskAnalytics.Evaluate(Enumerable.Repeat(0.01, 30).ToArray());

        Assert.That(report.HistoricalVaR, Is.Zero);
        Assert.That(report.HistoricalCVaR, Is.Zero);
        Assert.That(report.MaximumDrawdown, Is.EqualTo(0).Within(1e-12));
        Assert.That(report.AnnualizedVolatility, Is.EqualTo(0).Within(1e-12));
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(double.NaN)]
    public void RiskAnalyticsEvaluate_RejectsInvalidConfidence(double confidence)
    {
        Assert.Throws<ArgumentException>(() => RiskAnalytics.Evaluate(Enumerable.Repeat(0.01, 30).ToArray(), confidence));
    }

    [Test]
    public void RiskAnalyticsEvaluate_RejectsNonFiniteRiskFreeRate()
    {
        Assert.Throws<ArgumentException>(() =>
            RiskAnalytics.Evaluate(Enumerable.Repeat(0.01, 30).ToArray(), annualRiskFree: double.NaN));
    }
}
