using AlgoTrader.Infrastructure;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

using AlgoTrader.HostV6;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/orders")]
public sealed class OrdersController(EfTradingRepository repository) : ControllerBase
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
        [FromBody] OrderEntity order,
        CancellationToken cancellationToken)
    {
        var created = await repository.InsertOrderIntentAsync(
            order,
            JsonSerializer.Serialize(order),
            cancellationToken);
        return Ok(new
        {
            created
        });
    }
}
