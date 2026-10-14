using AlgoTrader.Application;
using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/sources")]
public sealed class SourcesController(IMacroVintageReader macro, IMarketObservationReader market, INewsEventReader events,
    INewsArticleReader articles, ICorporateReportReader equity, IInputSnapshotStore snapshots, SecCorporateReportImporter importer) : ControllerBase
{
    [HttpGet("macro/{series}")]
    public Task<IActionResult> ReadMacroAsync(string series, DateTimeOffset? asOfUtc = null, string temporalMode = "StrictObservedAsOf", CancellationToken cancellationToken = default) =>
        RespondAsync(async () => (await macro.ReadVintagesAsync(series, asOfUtc ?? DateTimeOffset.UtcNow, temporalMode, cancellationToken)).Select(NativeSourceEnvelopeFactory.Create).ToArray());

    [HttpGet("market/{symbol}")]
    public Task<IActionResult> ReadMarketAsync(string symbol, DateTimeOffset? fromUtc = null, DateTimeOffset? asOfUtc = null,
        string temporalMode = "StrictObservedAsOf", CancellationToken cancellationToken = default) =>
        RespondAsync(async () => (await market.ReadObservationsAsync(symbol, fromUtc ?? DateTimeOffset.UtcNow.AddYears(-1),
            asOfUtc ?? DateTimeOffset.UtcNow, temporalMode, cancellationToken)).Select(NativeSourceEnvelopeFactory.Create).ToArray());

    [HttpGet("news/events")]
    public Task<IActionResult> ReadNewsAsync(DateTimeOffset? asOfUtc = null, string temporalMode = "StrictObservedAsOf", int limit = 100,
        CancellationToken cancellationToken = default) =>
        RespondAsync(async () => (await events.ReadEventsAsync(asOfUtc ?? DateTimeOffset.UtcNow, temporalMode, limit, cancellationToken)).Select(NativeSourceEnvelopeFactory.Create).ToArray());

    [HttpGet("news/articles/{eventVersionId}")]
    public Task<IActionResult> ReadArticleAsync(string eventVersionId, DateTimeOffset? asOfUtc = null, string temporalMode = "StrictObservedAsOf",
        CancellationToken cancellationToken = default) =>
        RespondAsync(async () => await articles.ReadArticleAsync(eventVersionId, asOfUtc ?? DateTimeOffset.UtcNow, temporalMode, cancellationToken));

    [HttpGet("equity/{issuerId}")]
    public Task<IActionResult> ReadEquityAsync(string issuerId, DateTimeOffset? asOfUtc = null, string temporalMode = "StrictObservedAsOf",
        CancellationToken cancellationToken = default) =>
        RespondAsync(async () => (await equity.ReadReportsAsync(issuerId, asOfUtc ?? DateTimeOffset.UtcNow, temporalMode, cancellationToken)).Select(NativeSourceEnvelopeFactory.Create).ToArray());

    [HttpPost("equity/sec/import/{cik}")]
    public Task<IActionResult> ImportSecAsync(string cik, CancellationToken cancellationToken) =>
        RespondAsync(async () => await importer.ImportAsync(cik, cancellationToken));

    [HttpPost("snapshots")]
    public Task<IActionResult> FreezeAsync([FromBody] AnalysisContext context, CancellationToken cancellationToken) =>
        RespondAsync(async () => await snapshots.FreezeAsync(context, cancellationToken));

    [HttpGet("snapshots/{id}")]
    public Task<IActionResult> ReadSnapshotAsync(string id, CancellationToken cancellationToken) =>
        RespondAsync(async () => await snapshots.ReadAsync(id, cancellationToken));

    private async Task<IActionResult> RespondAsync(Func<Task<object?>> operation)
    {
        try
        {
            var result = await operation();
            return result is null ? NotFound() : Ok(result);
        }
        catch (ArgumentException exception)
        {
            return BadRequest(exception.Message);
        }
        catch (ContentReadLimitExceededException exception)
        {
            return StatusCode(StatusCodes.Status413PayloadTooLarge, exception.Message);
        }
        catch (InvalidDataException exception)
        {
            return UnprocessableEntity(exception.Message);
        }
        catch (InvalidOperationException exception)
        {
            return Conflict(exception.Message);
        }
    }
}
