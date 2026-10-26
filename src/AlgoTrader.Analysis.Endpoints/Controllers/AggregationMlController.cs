using System.Text.Json;
using AlgoTrader.Aggregation;
using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/agents/aggregation/ml")]
public sealed class AggregationMlController(MetaAggregationRunner runner) : ControllerBase
{
    [HttpGet("configuration")]
    public IActionResult Configuration() => Ok(runner.Configuration);

    [HttpPost("run")]
    public async Task<IActionResult> RunAsync(MetaAggregationRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await runner.RunAsync(request, cancellationToken));
        }
        catch (InvalidOperationException exception)
        {
            return Conflict(new
            {
                Reason = exception.Message
            });
        }
        catch (KeyNotFoundException exception)
        {
            return NotFound(new
            {
                Reason = exception.Message
            });
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or JsonException)
        {
            return UnprocessableEntity(new
            {
                Reason = exception.Message
            });
        }
    }
    [HttpPost("run-batch")]
    public async Task<IActionResult> RunManyAsync(MetaAggregationBatchRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await runner.RunManyAsync(request, cancellationToken));
        }
        catch (InvalidOperationException exception)
        {
            return Conflict(new
            {
                Reason = exception.Message
            });
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or JsonException)
        {
            return UnprocessableEntity(new
            {
                Reason = exception.Message
            });
        }
    }

}
