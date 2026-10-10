using AlgoTrader.Quant;
using NUnit.Framework;

namespace AlgoTrader.UnitTests;

public sealed class QuantAnalyticsTests
{
    [Test]
    public void BlackScholes_CallAndPut_SatisfyReferencePriceAndParity()
    {
        var call = BlackScholes.Evaluate(true, 100, 100, 1, 0.05, 0.2);
        var put = BlackScholes.Evaluate(false, 100, 100, 1, 0.05, 0.2);

        Assert.That(call.Price, Is.EqualTo(10.4506).Within(0.001));
        Assert.That(call.Price - put.Price, Is.EqualTo(100 - 100 * Math.Exp(-0.05)).Within(1e-6));
        Assert.That(call.Delta, Is.GreaterThan(0));
        Assert.That(call.Gamma, Is.GreaterThan(0));
        Assert.That(call.Vega, Is.GreaterThan(0));
    }

    [Test]
    public void BlackScholes_ImpliedVolatility_RecoversInputVolatility()
    {
        var price = BlackScholes.Evaluate(false, 97, 100, 0.75, 0.03, 0.35, 0.01).Price;

        var volatility = BlackScholes.ImpliedVolatility(false, price, 97, 100, 0.75, 0.03, 0.01);

        Assert.That(volatility, Is.EqualTo(0.35).Within(1e-6));
    }

    [TestCase(0)]
    [TestCase(-1)]
    public void BlackScholes_Evaluate_InvalidSpot_Throws(double spot)
    {
        Assert.Throws<ArgumentException>(() => BlackScholes.Evaluate(true, spot, 100, 1, 0.01, 0.2));
    }

    [Test]
    public void BlackScholes_ImpliedVolatility_RejectsArbitrageViolation()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => BlackScholes.ImpliedVolatility(true, 200, 100, 100, 1, 0.01));
    }

    [Test]
    public void Markowitz_Optimize_ReturnsLongOnlyWeightsOnSimplex()
    {
        var solution = Markowitz.Optimize(
            new[] { 0.08, 0.12 },
            new double[,] { { 0.04, 0.01 }, { 0.01, 0.09 } },
            riskAversion: 3);

        Assert.That(solution.Weights.Sum(), Is.EqualTo(1).Within(1e-9));
        Assert.That(solution.Weights, Has.All.GreaterThanOrEqualTo(0));
        Assert.That(solution.ExpectedReturn, Is.EqualTo(solution.Weights[0] * 0.08 + solution.Weights[1] * 0.12).Within(1e-8));
        Assert.That(solution.Volatility, Is.GreaterThan(0));
    }

    [Test]
    public void Markowitz_Optimize_RejectsAsymmetricCovariance()
    {
        Assert.Throws<ArgumentException>(() => Markowitz.Optimize(
            new[] { 0.08, 0.12 },
            new double[,] { { 0.04, 0.01 }, { 0.02, 0.09 } }));
    }

    [Test]
    public void RiskAnalytics_Evaluate_UsesEmpiricalLowerTail()
    {
        var returns = Enumerable.Range(0, 30).Select(i => i switch
        {
            0 => -0.10,
            1 => -0.09,
            2 => -0.08,
            _ => 0.01
        }).ToArray();

        var report = RiskAnalytics.Evaluate(returns, confidence: 0.90);

        Assert.That(report.HistoricalVaR, Is.EqualTo(0.08).Within(1e-12));
        Assert.That(report.HistoricalCVaR, Is.EqualTo(0.09).Within(1e-12));
        Assert.That(report.Observations, Is.EqualTo(30));
        Assert.That(report.MaximumDrawdown, Is.GreaterThan(0));
    }

    [Test]
    public void RiskAnalytics_Evaluate_RejectsInsufficientSamples()
    {
        Assert.Throws<ArgumentException>(() => RiskAnalytics.Evaluate(Enumerable.Repeat(0.01, 29).ToArray()));
    }

    [Test]
    public void Garch11_Forecast_AppliesOneStepVarianceRecursion()
    {
        var residuals = Enumerable.Range(0, 30).Select(i => i % 2 == 0 ? 0.02 : -0.02).ToArray();

        var result = Garch11.Forecast(residuals, 0.000001, 0.1, 0.8, lastVariance: 0.0004);

        Assert.That(result.NextVariance, Is.EqualTo(0.000361).Within(1e-12));
    }

    [Test]
    public void Garch11_Forecast_RejectsNonStationaryParameters()
    {
        var residuals = Enumerable.Repeat(0.01, 30).ToArray();

        Assert.Throws<ArgumentException>(() => Garch11.Forecast(residuals, 0.001, 0.4, 0.6));
    }

    [Test]
    public void FactorModel_Fit_RecoversSingleFactorExposure()
    {
        var factor = Enumerable.Range(0, 50).Select(i => Math.Sin(i * 0.7) * 0.03).ToArray();
        var asset = factor.Select(x => 0.002 + 1.25 * x).ToArray();

        var result = FactorModel.Fit(asset, new[] { factor });

        Assert.That(result.Intercept, Is.EqualTo(0.002).Within(0.001));
        Assert.That(result.Betas[0], Is.EqualTo(1.25).Within(0.001));
        Assert.That(result.RSquared, Is.GreaterThan(0.999));
    }

    [Test]
    public void ScenarioAnalytics_Evaluate_ComputesProbabilityWeightedPortfolioMoments()
    {
        var result = ScenarioAnalytics.Evaluate(
            new[] { 0.25, 0.75 },
            new[] { new[] { 0.10, -0.05 }, new[] { -0.20, 0.08 } },
            new[] { 0.6, 0.4 });

        Assert.That(result.ExpectedReturn, Is.EqualTo(-0.056).Within(1e-12));
        Assert.That(result.LossProbability, Is.EqualTo(0.75).Within(1e-12));
        Assert.That(result.ScenarioReturns[0], Is.EqualTo(0.04).Within(1e-12));
        Assert.That(result.ScenarioReturns[1], Is.EqualTo(-0.088).Within(1e-12));
    }

    [Test]
    public void WalkForward_Generate_RespectsEmbargoAndNonOverlappingTestWindows()
    {
        var folds = WalkForward.Generate(sampleCount: 100, trainingSize: 30, testSize: 10, embargo: 5);

        Assert.That(folds, Has.Count.EqualTo(6));
        Assert.That(folds[0].TrainEnd, Is.EqualTo(30));
        Assert.That(folds[0].TestStart, Is.EqualTo(35));
        Assert.That(folds[1].TestStartInclusive, Is.EqualTo(45));
    }
}