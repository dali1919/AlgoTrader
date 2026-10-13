using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/ai/datasets")]
public sealed class TrainingDatasetsController(ITrainingDatasetStore store) : ControllerBase
{
    [HttpPost]
    public Task<IActionResult> SaveAsync([FromBody] TrainingDatasetSnapshot snapshot, CancellationToken cancellationToken) =>
        throw new NotImplementedException(store.ToString());

    [HttpGet("{id}")]
    public Task<IActionResult> GetAsync(string id, CancellationToken cancellationToken) =>
        throw new NotImplementedException();
}
