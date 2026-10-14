using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/ai/event-validations")]
public sealed class EventEvidenceValidationsController(IEventEvidenceStore store) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> SaveAsync([FromBody] EventValidationRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await store.SaveAsync(request, cancellationToken));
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
        var validation = await store.GetAsync(id, cancellationToken);
        return validation is null ? NotFound() : Ok(validation);
    }
}
