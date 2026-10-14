using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/ai/datasets")]
public sealed class TrainingDatasetsController(ITrainingDatasetStore store) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> SaveAsync([FromBody] TrainingDatasetSnapshot snapshot, CancellationToken cancellationToken)
    {
        try
        {
            await store.SaveAsync(snapshot, cancellationToken);
            return Ok(new
            {
                snapshot.Id
            });
        }
        catch (ArgumentException exception)
        {
            return BadRequest(exception.Message);
        }
        catch (InvalidOperationException exception)
        {
            return Problem(exception.Message, statusCode: 422);
        }
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetAsync(string id, CancellationToken cancellationToken)
    {
        var snapshot = await store.GetAsync(id, cancellationToken);
        return snapshot is null ? NotFound() : Ok(snapshot);
    }
}
