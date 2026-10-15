using AlgoTrader.Prediction;
using Microsoft.AspNetCore.Mvc;

using AlgoTrader.HostV6;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/archive")]
public sealed class ArchiveController(
    IResearchArchive archive,
    HistoricalDocumentAdapters adapter,
    CommonCrawlWarcReader reader) : ControllerBase
{
    [HttpPost("snapshots")]
    public async Task<IActionResult> SaveSnapshotAsync(
        [FromBody] DocumentSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        await archive.SaveAsync(
            snapshot,
            cancellationToken);
        return Ok(new
        {
            snapshot.Id
        });
    }

    [HttpPost("gdelt/daily")]
    public async Task<IActionResult> ImportGdeltDailyAsync(
        [FromBody] ArchiveImportRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await adapter.ImportGdeltDailyAsync(request, cancellationToken));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new
            {
                error = exception.Message
            });
        }
    }

    [HttpPost("commoncrawl/lookup")]
    public async Task<IActionResult> FindCommonCrawlCapturesAsync(
        [FromBody] CrawlLookupRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await adapter.FindCommonCrawlCapturesAsync(request, cancellationToken));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new
            {
                error = exception.Message
            });
        }
    }

    [HttpGet("documents")]
    public async Task<IActionResult> ReadDocumentsAsync(
        [FromQuery] DateTimeOffset? asOf,
        [FromQuery] int? limit,
        CancellationToken cancellationToken)
    {
        if (HttpContext is not null)
        {
            Response.Headers["X-Document-Scope"] = "news";
        }
        return Ok(await adapter.ReadDocumentsAsync(
            asOf ?? DateTimeOffset.UtcNow,
            limit ?? 500,
            cancellationToken));
    }

    [HttpPost("commoncrawl/extract")]
    public async Task<IActionResult> ImportCommonCrawlAsync(
        [FromBody] CrawlExtractRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await reader.ImportAsync(request, cancellationToken));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new
            {
                error = exception.Message
            });
        }
    }
}
