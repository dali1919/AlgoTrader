using AlgoTrader.Prediction;
using Microsoft.AspNetCore.Mvc;

using AlgoTrader.HostV6;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/discovery/portfolio")]
public sealed class PortfolioBacktestsController : ControllerBase
{
    [HttpPost]
    public IActionResult Run([FromBody] ResearchPortfolioRequest request)
    {
        if (!request.TradablePricesConfirmed
            || string.IsNullOrWhiteSpace(request.BaseCurrency)
            || request.BaseCurrency.Length != 3
            || request.Market.Length > 500000
            || request.Forecasts.Length > 500000)
        {
            return BadRequest("Confirm tradable, consistently adjusted prices converted into a three-letter base currency");
        }

        return Ok(ResearchPortfolioBacktester.Run(request.Market, request.Forecasts, request.Settings));
    }
}
