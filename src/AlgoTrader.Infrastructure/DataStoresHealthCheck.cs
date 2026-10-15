using AlgoTrader.Application.Ports;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace AlgoTrader.Infrastructure;

public sealed class DataStoresHealthCheck(
    IMarketBarRepository market,
    IMacroVintageReader macro,
    INewsEventReader news,
    ICorporateReportReader equity) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var checks = new Dictionary<string, Func<Task>>
        {
            ["risk"] = async () =>
            {
                await market.ReadAsync("__READINESS__", now.AddDays(-1), now, 1, cancellationToken);
            },
            ["macro"] = async () =>
            {
                await macro.ReadVintagesAsync("__READINESS__", now, "StrictObservedAsOf", cancellationToken);
            },
            ["news"] = async () =>
            {
                await news.ReadEventsAsync(now, "StrictObservedAsOf", 1, cancellationToken);
            },
            ["equity"] = async () =>
            {
                await equity.ReadReportsAsync("sec:0000000000", now, "StrictObservedAsOf", cancellationToken);
            }
        };
        var outcomes = new Dictionary<string, object>();
        var failed = false;
        foreach (var check in checks)
        {
            try
            {
                await check.Value();
                outcomes[check.Key] = "reachable";
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                failed = true;
                outcomes[check.Key] = exception.GetType().Name;
            }
        }
        return failed ? HealthCheckResult.Unhealthy("Required Data stores unavailable", data: outcomes)
            : HealthCheckResult.Healthy("Selected Data stores reachable", outcomes);
    }
}
