using AlgoTrader.Application.Ports;
using AlgoTrader.Prediction;
using Microsoft.AspNetCore.Mvc;

using AlgoTrader.HostV6;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/ai")]
public sealed class AiModelsController(PredictionSqliteStore store, ITrainingDatasetStore? datasets = null) : ControllerBase
{
    [HttpPost("training-rows")]
    public async Task<IActionResult> UpsertTrainingRowsAsync(
        [FromBody] EventFeatureRow[] rows,
        CancellationToken cancellationToken)
    {
        return Ok(new
        {
            upserted = await store.UpsertRowsAsync(
                rows,
                cancellationToken)
        });
    }

    [HttpPost("models/train")]
    public async Task<IActionResult> TrainModelAsync(
        [FromBody] TrainEventModelRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Category)
            || request.Category.Length > 100
            || request.Cutoff > DateTimeOffset.UtcNow)
        {
            return BadRequest("Invalid category or future cutoff");
        }

        try
        {
            _ = datasets;
            var rows = await store.GetMatureRowsAsync(request.Category, request.Cutoff, cancellationToken);
            var model = EventProbabilityTrainer.Train(request.Category, rows, request.Cutoff, request.Options);
            await store.SaveModelAsync(model, cancellationToken);
            return Ok(model);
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

    [HttpPost("models/predict")]
    public async Task<IActionResult> PredictAsync(
        [FromBody] PredictEventRequest request,
        CancellationToken cancellationToken)
    {
        var model = await store.GetModelAsync(request.ModelId, cancellationToken);
        if (model is null)
        {
            return NotFound();
        }

        try
        {
            var forecast = EventProbabilityTrainer.Forecast(model, request.AsOf, request.Features);
            await store.SaveForecastAsync(forecast, cancellationToken);
            return Ok(forecast);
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

    [HttpGet("models/{id}")]
    public async Task<IActionResult> GetModelAsync(string id, CancellationToken cancellationToken)
    {
        var model = await store.GetModelAsync(id, cancellationToken);
        return model is null ? NotFound() : Ok(model);
    }
}

