using AlgoTrader.Prediction;
using Microsoft.AspNetCore.Mvc;

using AlgoTrader.HostV6;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/discovery")]
public sealed class DiscoveryController(DiscoveryOrchestrator runner) : ControllerBase
{
    [HttpPost("train-validate")]
    public async Task<IActionResult> TrainAndValidateAsync(
        [FromBody] DiscoveryTrainRequest request,
        CancellationToken cancellationToken)
    {
        return Ok(await runner.RunAsync(request, cancellationToken));
    }

    [HttpPost("run-stored")]
    public async Task<IActionResult> RunFromStoredDataAsync(
        [FromBody] StoredDiscoveryTrainRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await runner.RunFromStoredDataAsync(request, cancellationToken));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(
                new
                {
                    error = exception.Message
                });
        }
        catch (Exception exception) when (exception is InvalidOperationException or InvalidDataException)
        {
            return UnprocessableEntity(
                new
                {
                    error = exception.Message
                });
        }
    }

    [HttpGet("reports/{id}")]
    public async Task<IActionResult> GetReportAsync(string id, CancellationToken cancellationToken)
    {
        var json = await runner.GetReportAsync(id, cancellationToken);
        return json is null ? NotFound() : Content(json, "application/json");
    }
}
