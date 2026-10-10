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
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        CancellationToken cancellationToken)
    {
        var start = from ?? new DateOnly(2019, 1, 1);
        var end = to ?? DateOnly.FromDateTime(DateTime.UtcNow.Date.AddDays(-1));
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
