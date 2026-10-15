using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/document-versions")]
public sealed class DocumentManifestController(IDocumentManifestReader manifests, IDocumentReaderScopeResolver? scopes = null) : ControllerBase
{
    [HttpGet("{id}/manifest")]
    public async Task<IActionResult> ReadAsync(string id, CancellationToken cancellationToken, [FromQuery] string? scope = null)
    {
        try
        {
            var reader = scope is null ? manifests : (scopes ?? throw new ArgumentException("Scoped document readers are unavailable")).ResolveManifest(scope);
            var manifest = await reader.ReadManifestAsync(id, cancellationToken);
            return manifest is null ? NotFound() : Ok(manifest);
        }
        catch (ArgumentException exception)
        {
            return BadRequest(exception.Message);
        }
        catch (InvalidDataException exception)
        {
            return UnprocessableEntity(exception.Message);
        }
        catch (ContentReadLimitExceededException exception)
        {
            return StatusCode(StatusCodes.Status413PayloadTooLarge, exception.Message);
        }
    }
}
