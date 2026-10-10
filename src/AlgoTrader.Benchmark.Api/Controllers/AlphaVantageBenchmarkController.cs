using AlgoTrader.MarketData;
using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.Benchmark.Api.Controllers;

[Route("api/benchmark-test/alpha-vantage")]
public sealed class AlphaVantageBenchmarkController(
    IWeeklyMarketDataProvider provider,
    BenchmarkAssetCatalog assets) : BenchmarkControllerBase
{
    [HttpGet("weekly/{assetId}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> GetWeekly(
        string assetId,
        CancellationToken cancellationToken)
    {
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
            var bars = await provider.GetWeeklyBarsAsync(asset, cancellationToken);
            return Ok(new
            {
                provider = provider.Name,
                assetId,
                frequency = "weekly",
                barCount = bars.Count,
                bars = bars.TakeLast(20).Select(bar => new
                {
                    bar.TimestampUtc,
                    bar.Open,
                    bar.High,
                    bar.Low,
                    bar.Close,
                    bar.Volume
                })
            });
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return ProviderFailure(exception);
        }
    }
}
