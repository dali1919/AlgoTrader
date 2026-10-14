using AlgoTrader.Application.Ports;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;
using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api")]
public sealed class MarketDataController(
    ExternalDataHub hub,
    DataHubConnection connection,
    NewsCandidateStore newsStore,
    IMarketBarRepository marketBars,
    MarketHistorySynchronizer marketHistory) : ControllerBase
{
    [HttpPost("data/sync")]
    public async Task<IActionResult> SynchronizeAsync(CancellationToken cancellationToken)
    {
        return Ok(await hub.SynchronizeAsync(connection.Value, cancellationToken));
    }

    [HttpPost("data/market/bootstrap")]
    public async Task<IActionResult> BootstrapMarketHistoryAsync(CancellationToken cancellationToken)
    {
        return Ok(await hub.BootstrapMarketHistoryAsync(cancellationToken));
    }

    [HttpDelete("data/market/history")]
    public async Task<IActionResult> ClearMarketHistoryAsync(CancellationToken cancellationToken)
    {
        return Ok(await marketHistory.ClearAsync(cancellationToken));
    }

    [HttpGet("data/news")]
    public async Task<IActionResult> ReadNewsAsync(
        [FromQuery] int? limit,
        CancellationToken cancellationToken)
    {
        return Ok(await newsStore.ReadAsync(limit ?? 30, cancellationToken));
    }

    [HttpPost("market/bars/bulk")]
    public async Task<IActionResult> UpsertBarsAsync(
        [FromBody] MarketBarInput[] bars,
        CancellationToken cancellationToken)
    {
        return Ok(new
        {
            inserted = await marketBars.UpsertAsync(
                bars,
                cancellationToken)
        });
    }

    [HttpGet("market/bars/{symbol}")]
    public async Task<IActionResult> ReadBarsAsync(
        string symbol,
        [FromQuery] DateTimeOffset from,
        [FromQuery] DateTimeOffset to,
        [FromQuery] int? limit,
        CancellationToken cancellationToken)
    {
        return Ok(await marketBars.ReadAsync(symbol, from, to, limit ?? 1000, cancellationToken));
    }
}
