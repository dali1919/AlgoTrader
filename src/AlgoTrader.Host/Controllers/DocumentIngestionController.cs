using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/document-ingestion")]
public sealed class DocumentIngestionController(IDocumentIngestionStore store, IDocumentProvenanceStore provenance,
    DocumentIngestionReplayService replay) : ControllerBase
{
    [HttpGet("runs")]
    public async Task<IActionResult> ReadRunsAsync([FromQuery] int limit = 20, CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 100)
        {
            return BadRequest("Limit must be between 1 and 100.");
        }
        return Ok(await store.ReadRunsAsync(limit, cancellationToken));
    }

    [HttpGet("runs/{id}")]
    public async Task<IActionResult> ReadRunAsync(string id, CancellationToken cancellationToken)
    {
        var run = await store.GetRunAsync(id, cancellationToken);
        return run is null ? NotFound() : Ok(run);
    }

    [HttpGet("runs/{id}/items")]
    public async Task<IActionResult> ReadItemsAsync(string id, [FromQuery] bool issuesOnly = false, [FromQuery] int limit = 100,
        [FromQuery] int offset = 0, CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 1000 || offset < 0)
        {
            return BadRequest("Invalid pagination.");
        }
        if (await store.GetRunAsync(id, cancellationToken) is null)
        {
            return NotFound();
        }
        return Ok(await store.ReadItemsAsync(id, issuesOnly, limit, cancellationToken, offset));
    }

    [HttpGet("items/{id}/raw")]
    public async Task<IActionResult> ReadRawAsync(string id, CancellationToken cancellationToken)
    {
        var item = await store.GetItemAsync(id, cancellationToken);
        var capture = item?.CaptureId is null ? null : await provenance.GetCaptureAsync(item.CaptureId, cancellationToken);
        return capture?.RawBytes is null ? NotFound() : File(capture.RawBytes, "application/octet-stream", capture.Id + ".bin");
    }

    [HttpPost("replay")]
    public async Task<IActionResult> ReplayAsync([FromBody] DocumentReplayRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await replay.ReplayAsync(request, cancellationToken));
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (ArgumentException exception)
        {
            return BadRequest(exception.Message);
        }
        catch (InvalidOperationException exception)
        {
            return Conflict(exception.Message);
        }
    }
}
