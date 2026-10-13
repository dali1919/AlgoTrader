using AlgoTrader.Application.Ports;
using AlgoTrader.HistoricalIntelligence;
using Microsoft.AspNetCore.Mvc;

using AlgoTrader.HostV6;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/predictions")]
public sealed class PredictionsController(IHistoricalStore store) : ControllerBase
{
    [HttpPost("event-impact")]
    public async Task<IActionResult> PredictEventImpactAsync(
        [FromBody] PredictionRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await HistoricalPredictionEngine.PredictAsync(store, request, cancellationToken));
        }
        catch (InvalidOperationException exception)
        {
            return Problem(exception.Message, statusCode: 422);
        }
        catch (ArgumentException exception)
        {
            return BadRequest(exception.Message);
        }
    }
}
