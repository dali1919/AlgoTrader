using AlgoTrader.Trading;
using Microsoft.AspNetCore.Mvc;

using AlgoTrader.HostV6;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/strategy-configurations")]
public sealed class StrategyConfigurationsController(
    IStrategyConfigurationStore configStore,
    StrategyRegistry strategyRegistry) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> ListAsync(CancellationToken cancellationToken)
    {
        return Ok(await configStore.ListAsync(cancellationToken));
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> LoadAsync(string id, CancellationToken cancellationToken)
    {
        var saved = await configStore.LoadAsync(id, cancellationToken);
        return saved is null ? NotFound() : Ok(saved);
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> SaveAsync(
        string id,
        [FromBody] StrategyEngineSettings settings,
        CancellationToken cancellationToken)
    {
        foreach (var allocation in settings.Allocations)
        {
            strategyRegistry.Create(allocation.StrategyId);
        }

        await configStore.SaveAsync(id, settings, cancellationToken);
        return Ok(new
        {
            id
        });
    }
}
