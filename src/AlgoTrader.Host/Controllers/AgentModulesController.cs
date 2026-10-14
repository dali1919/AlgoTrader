using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/agents/modules")]
public sealed class AgentModulesController(AgentModuleCatalog catalog) : ControllerBase
{
    [HttpGet]
    public IActionResult Read() => Ok(catalog.Modules);
}
