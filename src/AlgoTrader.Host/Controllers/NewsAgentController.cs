using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/agents/news")]
public sealed class NewsAgentController(VerifiedNewsAgent agent, IConfiguration configuration) : ControllerBase
{
    [HttpGet("configuration")]
    public IActionResult Configuration() => Ok(agent.Configuration);

    [HttpPost("run")]
    public async Task<IActionResult> RunAsync(AnalysisContext context, CancellationToken cancellationToken)
    {
        if (!configuration.GetValue<bool>("Agents:News:Enabled"))
        {
            return Conflict(new
            {
                Reason = "News agent is disabled. Enable Agents:News:Enabled for explicit manual execution."
            });
        }
        try
        {
            return Ok(await agent.RunAsync(context, cancellationToken));
        }
        catch (InvalidOperationException exception)
        {
            return Conflict(new
            {
                Reason = exception.Message
            });
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or KeyNotFoundException)
        {
            return UnprocessableEntity(new
            {
                Reason = exception.Message
            });
        }
    }
}
