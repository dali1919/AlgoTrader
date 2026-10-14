using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/agents/risk")]
public sealed class RiskAgentController(VerifiedRiskAgent agent, IConfiguration configuration) : ControllerBase
{
    [HttpPost("run")]
    public Task<IActionResult> RunAsync(AnalysisContext context, CancellationToken cancellationToken)
    {
        _ = agent;
        _ = configuration;
        throw new NotSupportedException("RED: explicit manual risk endpoint not implemented.");
    }
}
