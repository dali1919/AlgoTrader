using System.Text.Json;
using AlgoTrader.Aggregation;
using AlgoTrader.Application.Ports;
using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/agents/aggregation")]
public sealed class AggregationController(VerifiedAggregationRunner runner, IAggregationStore store, IConfiguration configuration) : ControllerBase
{
    [HttpGet("configuration")]
    public IActionResult Configuration() => Ok(runner.Configuration);

    [HttpPost("run")]
    public async Task<IActionResult> RunAsync(AggregationRequest request, CancellationToken cancellationToken)
    {
        if (!configuration.GetValue<bool>("Agents:Aggregation:Enabled"))
        {
            return Conflict(new
            {
                Reason = "Aggregation is disabled. Enable Agents:Aggregation:Enabled for manual execution."
            });
        }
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
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or KeyNotFoundException or JsonException)
        {
            return UnprocessableEntity(new
            {
                Reason = exception.Message
            });
        }
    }

    [HttpGet("results/{requestKey}")]
    public async Task<IActionResult> ReadAsync(string requestKey, CancellationToken cancellationToken)
    {
        var result = await store.ReadAsync(requestKey, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }
}
