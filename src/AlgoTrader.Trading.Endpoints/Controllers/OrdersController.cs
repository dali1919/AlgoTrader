using AlgoTrader.Trading;
using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/orders")]
public sealed class OrdersController(IOrderStore repository) : ControllerBase
{
    [HttpGet("recent")]
    public async Task<IActionResult> ReadRecentAsync(
        [FromQuery] int? limit,
        CancellationToken cancellationToken)
    {
        return Ok(await repository.RecentOrdersAsync(limit ?? 50, cancellationToken));
    }

    [HttpPost("intent")]
    public async Task<IActionResult> CreateIntentAsync(
        [FromBody] TradingOrder order,
        CancellationToken cancellationToken)
    {
        var created = await repository.InsertOrderIntentAsync(
            order,
            cancellationToken);
        return Ok(new
        {
            created
        });
    }
}
