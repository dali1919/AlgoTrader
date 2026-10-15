using AlgoTrader.Trading;

namespace AlgoTrader.Infrastructure;

public sealed class TradingDbHealthCheck(ITradingPersistence persistence) : Microsoft.Extensions.Diagnostics.HealthChecks.IHealthCheck
{
    public async Task<Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult> CheckHealthAsync(Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            return await persistence.CanConnectAsync(cancellationToken) ? Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy("Trading storage reachable") : Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Unhealthy("Trading storage unavailable");
        }
        catch (Exception e)
        {
            return Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Unhealthy("Trading storage check failed", e);
        }
    }
}
