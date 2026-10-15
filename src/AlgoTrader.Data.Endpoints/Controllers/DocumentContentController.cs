using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/document-versions")]
public sealed class DocumentContentController(IDocumentContentReader content, IDocumentReaderScopeResolver? scopes = null) : ControllerBase
{
    [HttpGet("{id}/text")]
    public async Task<IActionResult> ReadTextAsync(string id, CancellationToken cancellationToken, [FromQuery] string? scope = null)
    {
        try
        {
            var reader = scope is null ? content : (scopes ?? throw new ArgumentException("Scoped document readers are unavailable")).ResolveContent(scope);
            var descriptor = await reader.GetDescriptorAsync(id, cancellationToken);
            var stream = await reader.OpenFullTextUtf8Async(id, cancellationToken);
            if (HttpContext is not null)
            {
                Response.Headers.ETag = "\"" + descriptor.ContentHash + "\"";
            }
            return File(stream, "text/plain; charset=utf-8");
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (ContentReadLimitExceededException exception)
        {
            return StatusCode(StatusCodes.Status413PayloadTooLarge, exception.Message);
        }
        catch (InvalidDataException exception)
        {
            return UnprocessableEntity(exception.Message);
        }
        catch (ArgumentException exception)
        {
            return BadRequest(exception.Message);
        }
    }
}
