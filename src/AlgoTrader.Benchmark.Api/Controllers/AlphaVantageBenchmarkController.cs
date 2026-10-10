using AlgoTrader.MarketData;
using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.Benchmark.Api.Controllers;

[Route("api/benchmark-test/alpha-vantage")]
public sealed class AlphaVantageBenchmarkController(
    IIntradayMarketDataProvider provider,
    BenchmarkAssetCatalog assets) : BenchmarkControllerBase
{
    [HttpGet("intraday/{assetId}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> GetIntraday(
        string assetId,
        [FromQuery] string interval = "5min",
        CancellationToken cancellationToken = default)
    {
        if (interval is not ("1min" or "5min"))
        {
            return BadRequest("Supported intervals are 1min and 5min.");
        }

        MarketDataAsset asset;
        try
        {
            asset = assets.GetRequired(assetId);
        }
        catch (KeyNotFoundException exception)
        {
            return BadRequest(exception.Message);
        }

        try
        {
            var bars = await provider.GetLatestIntradayBarsAsync(asset, interval, cancellationToken);
            return Ok(new
            {
                provider = provider.Name,
                assetId,
                interval,
                barCount = bars.Count,
                bars = bars.TakeLast(20).Select(bar => new { bar.TimestampUtc, bar.Open, bar.High, bar.Low, bar.Close, bar.Volume })
            });
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return ProviderFailure(exception);
        }
    }
}
