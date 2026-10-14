using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.Host.Controllers;

[ApiController]
[Route("api/calendars")]
public sealed class CalendarsController(ITradingCalendarStore store) : ControllerBase
{
    [HttpPost("snapshots")]
    public async Task<IActionResult> SaveAsync([FromBody] TradingCalendarSnapshot snapshot, CancellationToken cancellationToken)
    {
        try
        {
            await store.SaveAsync(snapshot, cancellationToken);
            return Ok(new
            {
                snapshot.Id,
                snapshot.CalendarId
            });
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new
            {
                error = exception.Message
            });
        }
        catch (InvalidOperationException exception)
        {
            return UnprocessableEntity(new
            {
                error = exception.Message
            });
        }
    }

    [HttpGet("{calendarId}")]
    public async Task<IActionResult> GetAsync(string calendarId, [FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken cancellationToken)
    {
        if (from > to)
        {
            return BadRequest(new
            {
                error = "Invalid calendar window."
            });
        }

        var snapshot = await store.GetCoveringAsync(calendarId, from, to, cancellationToken);
        return snapshot is null ? NotFound() : Ok(snapshot);
    }
}
