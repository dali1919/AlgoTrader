using AlgoTrader.HistoricalIntelligence;
using Microsoft.AspNetCore.Mvc;

using AlgoTrader.HostV6;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/macro")]
public sealed class MacroController(
    IMacroVintageStore store,
    ExternalDataHub dataHub) : ControllerBase
{
    [HttpPost("sync")]
    public async Task<IActionResult> SynchronizeAsync(CancellationToken cancellationToken)
    {
        return Ok(await dataHub.SynchronizeMacroAsync(
            cancellationToken));
    }

    [HttpGet("vintages")]
    public async Task<IActionResult> ReadVintagesAsync(
        [FromQuery] string series,
        [FromQuery] DateTimeOffset asOf,
        CancellationToken cancellationToken)
    {
        return Ok(await store.ReadAsync(series, asOf, cancellationToken));
    }
}
