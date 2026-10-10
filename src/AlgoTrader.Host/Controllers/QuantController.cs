using AlgoTrader.Quant;
using Microsoft.AspNetCore.Mvc;

using AlgoTrader.HostV6;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/quant")]
public sealed class QuantController : ControllerBase
{
    [HttpPost("risk")]
    public IActionResult EvaluateRisk([FromBody] RiskRequest request)
    {
        return Ok(RiskAnalytics.Evaluate(
            request.DailyReturns,
            request.Confidence,
            request.AnnualRiskFreeRate));
    }

    [HttpPost("factors")]
    public IActionResult FitFactors([FromBody] FactorRequest request)
    {
        return Ok(FactorModel.Fit(request.AssetReturns, request.Factors, request.Ridge));
    }

    [HttpPost("scenarios")]
    public IActionResult EvaluateScenarios([FromBody] ScenarioRequest request)
    {
        return Ok(ScenarioAnalytics.Evaluate(request.Probabilities, request.AssetReturns, request.Weights));
    }

    [HttpPost("garch")]
    public IActionResult ForecastGarch([FromBody] GarchRequest request)
    {
        return Ok(Garch11.Forecast(
            request.Residuals,
            request.Omega,
            request.Alpha,
            request.Beta,
            request.LastVariance));
    }

    [HttpPost("walk-forward")]
    public IActionResult GenerateWalkForward([FromBody] WalkForwardRequest request)
    {
        return Ok(WalkForward.Generate(request.Samples, request.Train, request.Test, request.Embargo));
    }

    [HttpPost("black-scholes")]
    public IActionResult EvaluateBlackScholes([FromBody] OptionRequest request)
    {
        return Ok(BlackScholes.Evaluate(
            request.IsCall,
            request.Spot,
            request.Strike,
            request.Years,
            request.Rate,
            request.Volatility,
            request.DividendYield));
    }

    [HttpPost("implied-volatility")]
    public IActionResult CalculateImpliedVolatility([FromBody] ImpliedVolRequest request)
    {
        return Ok(new
        {
            volatility = BlackScholes.ImpliedVolatility(
                request.IsCall,
                request.MarketPrice,
                request.Spot,
                request.Strike,
                request.Years,
                request.Rate,
                request.DividendYield)
        });
    }

    [HttpPost("capm")]
    public IActionResult FitCapm([FromBody] CapmRequest request)
    {
        return Ok(Capm.Fit(request.AssetReturns, request.MarketReturns, request.AnnualRiskFreeRate));
    }

    [HttpPost("markowitz")]
    public IActionResult OptimizeMarkowitz([FromBody] MarkowitzRequest request)
    {
        var assetCount = request.ExpectedReturns.Length;
        if (request.Covariance.Length != assetCount
            || request.Covariance.Any(row => row.Length != assetCount))
        {
            return BadRequest("Covariance must be NxN");
        }

        var covariance = new double[assetCount, assetCount];
        for (var row = 0; row < assetCount; row++)
        {
            for (var column = 0; column < assetCount; column++)
            {
                covariance[row, column] = request.Covariance[row][column];
            }
        }

        return Ok(Markowitz.Optimize(request.ExpectedReturns, covariance, request.RiskAversion));
    }

    [HttpPost("event-study")]
    public IActionResult EvaluateEventStudy([FromBody] EventStudyRequest request)
    {
        return Ok(EventStudy.Evaluate(
            request.AssetReturns,
            request.BenchmarkReturns,
            request.Alpha,
            request.Beta));
    }
}
