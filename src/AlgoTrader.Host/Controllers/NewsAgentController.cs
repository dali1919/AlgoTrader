using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/agents/news")]
public sealed class NewsAgentController(VerifiedNewsAgent agent, IConfiguration configuration) : ControllerBase
{
    [HttpPost("run")]
    public Task<IActionResult> RunAsync(AnalysisContext context, CancellationToken cancellationToken)
    {
        _ = agent;
        _ = configuration;
        throw new NotSupportedException("RED: explicit manual news endpoint not implemented.");
    }
}
