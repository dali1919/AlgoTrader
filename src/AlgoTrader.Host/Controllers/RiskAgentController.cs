using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/agents/risk")]
public sealed class RiskAgentController(VerifiedRiskAgent agent, IConfiguration configuration) : ControllerBase
{
    [HttpGet("configuration")]
    public IActionResult Configuration() => Ok(agent.Configuration);

    [HttpPost("run")]
    public async Task<IActionResult> RunAsync(AnalysisContext context, CancellationToken cancellationToken)
    {
        if (!configuration.GetValue<bool>("Agents:Risk:Enabled"))
        {
            return Conflict(new
            {
                Reason = "Risk agent is disabled. Enable Agents:Risk:Enabled for explicit manual execution."
            });
        }
        try
        {
            return Ok(await agent.RunAsync(context, cancellationToken));
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException)
        {
            return UnprocessableEntity(new
            {
                Reason = exception.Message
            });
        }
    }
}
