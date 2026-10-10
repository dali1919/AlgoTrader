using AlgoTrader.MarketData;
using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.Benchmark.Api.Controllers;

[Route("api/benchmark-test/twelve-data")]
public sealed class TwelveDataBenchmarkController(
    IEnumerable<IMarketHistoryProvider> providers,
    BenchmarkAssetCatalog assets) : BenchmarkControllerBase
{
    [HttpGet("history")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> GetHistory(
        [FromQuery] string? from,
        [FromQuery] string? to,
        CancellationToken cancellationToken)
    {
        var defaultStart = new DateOnly(2019, 1, 1);
        var defaultEnd = DateOnly.FromDateTime(DateTime.UtcNow.Date.AddDays(-1));
        if (!TryParseQueryDate(from, defaultStart, out var start)
            || !TryParseQueryDate(to, defaultEnd, out var end))
        {
            return BadRequest("Dates must use yyyy-MM-dd or dd-MM-yyyy format.");
        }

        if (!IsValidDateRange(start, end))
        {
            return BadRequest("The date range must be valid and end no later than today.");
        }

        var provider = providers.Single(item => item.Name == "TwelveData");
        try
        {
            var bars = await provider.GetDailyBarsAsync(new MarketHistoryRequest(assets.All, start, end), cancellationToken);
            return Ok(Summarize(provider.Name, start, end, bars));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return ProviderFailure(exception);
        }
    }
}
