using AlgoTrader.Application;
using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/fed")]
public sealed class FedController(IFedRssDocumentSynchronizer synchronizer) : ControllerBase
{
    [HttpPost("sync")]
    public async Task<IActionResult> SynchronizeAsync(CancellationToken cancellationToken)
    {
        return Ok(await synchronizer.SynchronizeAsync(cancellationToken));
    }

    [HttpPost("backfill")]
    public async Task<IActionResult> BackfillAsync(
        [FromQuery] int startYear = 1936,
        CancellationToken cancellationToken = default)
    {
        return Ok(await synchronizer.BackfillArchivesAsync(startYear, cancellationToken));
    }
}
