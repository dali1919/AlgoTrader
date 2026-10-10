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

    [HttpGet("reports/{id}")]
    public async Task<IActionResult> GetReportAsync(string id, CancellationToken cancellationToken)
    {
        var json = await runner.GetReportAsync(id, cancellationToken);
        return json is null ? NotFound() : Content(json, "application/json");
    }
}
