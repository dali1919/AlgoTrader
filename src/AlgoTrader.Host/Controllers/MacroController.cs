using AlgoTrader.HistoricalIntelligence;
using Microsoft.AspNetCore.Mvc;

using AlgoTrader.HostV6;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/macro")]
public sealed class MacroController(MacroVintageStore store) : ControllerBase
{
    [HttpGet("vintages")]
    public async Task<IActionResult> ReadVintagesAsync(
        [FromQuery] string series,
        [FromQuery] DateTimeOffset asOf,
        CancellationToken cancellationToken)
    {
        return Ok(await store.ReadAsync(series, asOf, cancellationToken));
    }
}
