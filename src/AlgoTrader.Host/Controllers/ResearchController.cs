using AlgoTrader.Application;
using Microsoft.AspNetCore.Mvc;

using AlgoTrader.HostV6;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/research")]
public sealed class ResearchController(
    global::ResearchOptions options,
    AutonomousResearchAgent agent) : ControllerBase
{
    [HttpPost("run")]
    public async Task<IActionResult> RunAsync(
        [FromQuery] string topic,
        CancellationToken cancellationToken)
    {
        if (!options.Enabled)
        {
            return Problem("Research is disabled", statusCode: 403);
        }

        if (string.IsNullOrWhiteSpace(topic) || topic.Length > 180)
        {
            return BadRequest("topic required (max 180 chars)");
        }

        return Ok(await agent.RunAsync(topic, new ResearchAgentPolicy(), cancellationToken));
    }
}
