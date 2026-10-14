using AlgoTrader.Trading;
using Microsoft.AspNetCore.Mvc;

using AlgoTrader.HostV6;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/backtest")]
public sealed class BacktestsController : ControllerBase
{
    [HttpPost]
    public IActionResult Run([FromBody] BacktestRequest request)
    {
        IBarStrategy strategy = request.Strategy.ToLowerInvariant() switch
        {
            "momentum" => new MomentumStrategy(request.Fast),
            "sma" => new MovingAverageCross(request.Fast, request.Slow),
            _ => throw new ArgumentException("strategy must be momentum or sma")
        };

        return Ok(Backtester.Run(
            request.Bars,
            strategy,
            new BacktestSettings(request.InitialCapital, request.CommissionBps, request.SlippageBps),
            new RiskLimits(request.MaxPositionFraction, request.MaxDrawdownStop)));
    }
}
