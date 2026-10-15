using AlgoTrader.Trading;
using Microsoft.AspNetCore.Mvc;

using AlgoTrader.HostV6;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/strategy-state")]
public sealed class StrategyStateController(
    IPositionStateStore stateStore,
    EventDrivenStateMachine stateMachine) : ControllerBase
{
    [HttpPost("{portfolio}/{symbol}")]
    public async Task<IActionResult> AdvanceAsync(
        string portfolio,
        string symbol,
        [FromBody] EventRiskUpdate update,
        CancellationToken cancellationToken)
    {
        var previous = await stateStore.LoadAsync(portfolio, symbol, cancellationToken);
        var next = stateMachine.Advance(symbol, previous, update.RiskProbability, update.AsOf);
        await stateStore.SaveAsync(portfolio, next, cancellationToken);
        return Ok(next);
    }

    [HttpGet("{portfolio}/{symbol}")]
    public async Task<IActionResult> LoadAsync(
        string portfolio,
        string symbol,
        CancellationToken cancellationToken)
    {
        var state = await stateStore.LoadAsync(portfolio, symbol, cancellationToken);
        return state is null ? NotFound() : Ok(state);
    }
}
