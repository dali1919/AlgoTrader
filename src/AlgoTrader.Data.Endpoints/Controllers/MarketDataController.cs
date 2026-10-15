using System.Globalization;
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
    INewsCandidateStore newsStore,
    IMarketBarRepository marketBars,
    MarketHistorySynchronizer marketHistory) : ControllerBase
{
    [HttpPost("data/sync")]
    public async Task<IActionResult> SynchronizeAsync(CancellationToken cancellationToken)
    {
        return Ok(await hub.SynchronizeAsync(cancellationToken));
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
        if (bars.Length > 100000)
        {
            return Problem(statusCode: StatusCodes.Status413PayloadTooLarge, title: "A market batch cannot exceed 100000 bars.");
        }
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
        [FromQuery] string from,
        [FromQuery] string to,
        [FromQuery] int? limit,
        CancellationToken cancellationToken)
    {
        return Ok(await marketBars.ReadAsync(symbol, ParseBoundary(from), ParseBoundary(to), limit ?? 1000, cancellationToken));
    }
    private static DateTimeOffset ParseBoundary(string value)
    {
        // A date alone denotes UTC midnight. Intraday timestamps must carry an explicit offset.
        if (DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            return new(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        }
        if (value is not null && System.Text.RegularExpressions.Regex.IsMatch(value, @"T.*(Z|[+-]\d{2}:\d{2})$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var timestamp))
        {
            return timestamp.ToUniversalTime();
        }
        throw new ArgumentException("Use yyyy-MM-dd (UTC midnight) or an ISO timestamp with an explicit UTC offset.");
    }
}
