using AlgoTrader.Application.Ports;
using AlgoTrader.HistoricalIntelligence;
using Microsoft.AspNetCore.Mvc;

using AlgoTrader.HostV6;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/historical")]
public sealed class HistoricalController(IHistoricalStore store) : ControllerBase
{
    [HttpPost("events")]
    public async Task<IActionResult> UpsertEventAsync(
        [FromBody] HistoricalEvent historicalEvent,
        CancellationToken cancellationToken)
    {
        await store.UpsertEventAsync(
            historicalEvent,
            cancellationToken);
        return Ok(new
        {
            historicalEvent.Id
        });
    }

    [HttpPost("bars")]
    public async Task<IActionResult> UpsertBarsAsync(
        [FromBody] HistoricalBar[] bars,
        CancellationToken cancellationToken)
    {
        if (bars.Length > 100000)
        {
            return BadRequest("Max 100000 bars");
        }

        await store.UpsertBarsAsync(
            bars,
            cancellationToken);
        return Ok(new
        {
            count = bars.Length
        });
    }

    [HttpPost("contexts")]
    public async Task<IActionResult> UpsertContextAsync(
        [FromBody] HistoricalContext historicalContext,
        CancellationToken cancellationToken)
    {
        await store.UpsertContextAsync(
            historicalContext,
            cancellationToken);
        return Ok(new
        {
            historicalContext.EventId
        });
    }

    [HttpGet("events")]
    public async Task<IActionResult> ReadEventsAsync(CancellationToken cancellationToken)
    {
        return Ok(await store.EventsAsync(DateTimeOffset.UtcNow, cancellationToken));
    }

    [HttpPost("impacts")]
    public IActionResult CalculateImpacts([FromBody] ImpactRequest request)
    {
        return Ok(HistoricalAnalytics.CalculateImpacts(
            request.Event,
            request.AssetBars,
            request.BenchmarkBars,
            request.Horizons,
            request.Alpha,
            request.Beta));
    }

    [HttpPost("forecast")]
    public async Task<IActionResult> ForecastAsync(
        [FromBody] ForecastRequest request,
        CancellationToken cancellationToken)
    {
        var candidates = await store.AnalogsAsync(request.AsOf, request.Category, cancellationToken);
        var matches = HistoricalAnalytics.FindAnalogs(
            request.Target,
            candidates,
            request.AsOf,
            request.MaxAnalogs);
        return Ok(HistoricalAnalytics.Forecast(
            request.Symbol,
            request.HorizonBars,
            matches,
            request.HistoricalImpacts));
    }
}
