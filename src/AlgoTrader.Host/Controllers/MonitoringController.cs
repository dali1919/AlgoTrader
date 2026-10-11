using AlgoTrader.Application;
using AlgoTrader.Domain;
using Microsoft.AspNetCore.Mvc;

using AlgoTrader.HostV6;

namespace AlgoTrader.Host.Controllers;

[ApiController]
public sealed class MonitoringController(
    IBudgetGuard budgetGuard,
    IRepository repository) : ControllerBase
{
    [HttpGet("/api/budget")]
    public async Task<IActionResult> GetBudgetAsync(CancellationToken cancellationToken)
    {
        return Ok(await budgetGuard.GetStatusAsync(cancellationToken));
    }

    [HttpGet("/api/signals")]
    public async Task<IActionResult> GetSignalsAsync(CancellationToken cancellationToken)
    {
        return Ok(await repository.LatestSignalsAsync(30, cancellationToken));
    }

    [HttpGet("/api/documents")]
    public async Task<IActionResult> GetDocumentsAsync(CancellationToken cancellationToken)
    {
        var documents = await repository.LatestDocumentsAsync(30, cancellationToken);
        return Ok(documents.Select(document => new
        {
            document.Id,
            document.Title,
            document.Url,
            document.Mission,
            document.FirstSeenAt,
            document.Sha256
        }));
    }
}
