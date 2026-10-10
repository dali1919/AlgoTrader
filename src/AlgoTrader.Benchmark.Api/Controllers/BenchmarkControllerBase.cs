using System.Globalization;
using AlgoTrader.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.Benchmark.Api.Controllers;

[ApiController]
public abstract class BenchmarkControllerBase : ControllerBase
{
    protected static object Summarize(string provider, DateOnly from, DateOnly to, IReadOnlyList<MarketBarInput> bars)
    {
        return new
        {
            provider,
            from,
            to,
            barCount = bars.Count,
            assets = bars.GroupBy(bar => bar.Symbol, StringComparer.OrdinalIgnoreCase)
                .OrderBy(group => group.Key)
                .Select(group => new
                {
                    assetId = group.Key,
                    barCount = group.Count(),
                    firstDate = group.Min(bar => bar.TimestampUtc),
                    lastDate = group.Max(bar => bar.TimestampUtc),
                    latestBars = group.OrderByDescending(bar => bar.TimestampUtc).Take(2)
                        .OrderBy(bar => bar.TimestampUtc)
                        .Select(bar => new { bar.TimestampUtc, bar.Open, bar.High, bar.Low, bar.Close, bar.Volume })
                })
        };
    }

    protected ObjectResult ProviderFailure(Exception exception)
    {
        return Problem(
            title: "Provider request failed",
            detail: exception.Message,
            statusCode: StatusCodes.Status502BadGateway);
    }

    protected static bool TryParseQueryDate(
        string? value,
        DateOnly defaultValue,
        out DateOnly date)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            date = defaultValue;
            return true;
        }

        return DateOnly.TryParseExact(
            value,
            ["yyyy-MM-dd", "dd-MM-yyyy"],
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out date);
    }

    protected static bool IsValidDateRange(DateOnly from, DateOnly to)
    {
        return from <= to && to <= DateOnly.FromDateTime(DateTime.UtcNow);
    }
}
