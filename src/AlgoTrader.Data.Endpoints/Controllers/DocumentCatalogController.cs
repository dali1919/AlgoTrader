using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.Host.Controllers;

[ApiController]
public sealed class DocumentCatalogController(IDocumentCatalogReader catalog) : ControllerBase
{
    [HttpGet("api/archive/document-versions")]
    public Task<IActionResult> ReadAsync(string? scope = null, string? provider = null, DateTimeOffset? asOfUtc = null,
        DateTimeOffset? publishedFromUtc = null, DateTimeOffset? publishedToUtc = null, string? status = null,
        string? sourceUrl = null, bool includeHistory = false, int offset = 0, int limit = 50, string? cursor = null, CancellationToken cancellationToken = default) =>
        RespondAsync(new(asOfUtc ?? DateTimeOffset.UtcNow, scope, provider, publishedFromUtc, publishedToUtc, status,
            sourceUrl, includeHistory, offset, limit, cursor), cancellationToken);

    [HttpGet("api/fed/documents")]
    public Task<IActionResult> ReadFedAsync(DateTimeOffset? asOfUtc = null, DateTimeOffset? publishedFromUtc = null,
        DateTimeOffset? publishedToUtc = null, string? status = null, string? sourceUrl = null, bool includeHistory = false,
        int offset = 0, int limit = 50, string? cursor = null, CancellationToken cancellationToken = default) =>
        RespondAsync(new(asOfUtc ?? DateTimeOffset.UtcNow, "macro", "fed-rss", publishedFromUtc, publishedToUtc, status,
            sourceUrl, includeHistory, offset, limit, cursor), cancellationToken);

    private async Task<IActionResult> RespondAsync(DocumentCatalogQuery query, CancellationToken cancellationToken)
    {
        try
        {
            query.Validate();
            return Ok(await catalog.ReadAsync(query, cancellationToken));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(exception.Message);
        }
        catch (InvalidDataException exception)
        {
            return UnprocessableEntity(exception.Message);
        }
    }
}
