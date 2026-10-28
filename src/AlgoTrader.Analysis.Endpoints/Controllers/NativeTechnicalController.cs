using AlgoTrader.HostV6;
using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/technical")]
public sealed class NativeTechnicalController(NativeTechnicalPipeline pipeline) : ControllerBase
{
    [HttpPost("models/train")]
    public Task<IActionResult> TrainAsync(NativeTechnicalTrainingRequest request, CancellationToken cancellationToken)
        => ExecuteAsync(async () =>
        {
            var artifact = await pipeline.TrainAsync(request, cancellationToken);
            return Ok(new
            {
                artifact.Id,
                artifact.EngineId,
                artifact.TargetId,
                artifact.SchemaId,
                artifact.KnowledgeThrough,
                PredictiveValidation = "NotEstablished",
                Usage = "ResearchOnly"
            });
        });

    [HttpGet("models/{id}")]
    public Task<IActionResult> ModelAsync(string id, CancellationToken cancellationToken)
        => ExecuteAsync(async () => Ok(await pipeline.ReadModelAsync(id, cancellationToken)));

    [HttpPost("predictions")]
    public Task<IActionResult> PredictAsync(NativeTechnicalPredictionRequest request, CancellationToken cancellationToken)
        => ExecuteAsync(async () => Ok(await pipeline.PredictAsync(request, cancellationToken)));

    [HttpGet("predictions/{requestId}")]
    public Task<IActionResult> ReadAsync(string requestId, CancellationToken cancellationToken)
        => ExecuteAsync(async () =>
        {
            var prediction = await pipeline.ReadPredictionAsync(requestId, cancellationToken);
            return prediction is null ? NotFound() : Ok(prediction);
        });

    private async Task<IActionResult> ExecuteAsync(Func<Task<IActionResult>> action)
    {
        try
        {
            return await action();
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new
            {
                Reason = "Native technical model or evidence was not found."
            });
        }
        catch (InvalidDataException)
        {
            return UnprocessableEntity(new
            {
                Reason = "Native coverage, financial conventions or stored integrity failed validation."
            });
        }
        catch (InvalidOperationException)
        {
            return Conflict(new
            {
                Reason = "Native technical operation conflicts with an existing request or active operation."
            });
        }
    }
}
