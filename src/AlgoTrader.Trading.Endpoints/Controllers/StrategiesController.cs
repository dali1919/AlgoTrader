using AlgoTrader.Trading;
using Microsoft.AspNetCore.Mvc;

using AlgoTrader.HostV6;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/strategies")]
public sealed class StrategiesController(
    StrategyRegistry strategyRegistry,
    PortfolioCoordinator portfolioCoordinator) : ControllerBase
{
    [HttpGet]
    public IActionResult List()
    {
        return Ok(strategyRegistry.List());
    }

    [HttpPost("evaluate")]
    public IActionResult Evaluate([FromBody] StrategyEvaluationRequest request)
    {
        return Ok(portfolioCoordinator.Evaluate(request.Snapshot, request.Settings));
    }

    [HttpPost("backtest")]
    public IActionResult Backtest([FromBody] MultiStrategyBacktestRequest request)
    {
        return Ok(MultiAssetBacktester.Run(
            request.Market,
            portfolioCoordinator,
            request.StrategySettings,
            request.BacktestSettings,
            request.EventRiskByDate));
    }
}
