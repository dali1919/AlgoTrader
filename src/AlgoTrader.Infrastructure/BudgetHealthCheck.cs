using AlgoTrader.Application;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace AlgoTrader.Infrastructure;

public sealed class BudgetHealthCheck(IBudgetGuard budgetGuard) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var status = await budgetGuard.GetStatusAsync(cancellationToken);
        if (status.MonthlyLimitUsd <= 0 || status.DailyLimitUsd <= 0)
        {
            return HealthCheckResult.Unhealthy("Budget limits must be greater than zero.");
        }

        var monthlyUsed = status.SpentMonthUsd + status.ReservedMonthUsd;
        var dailyUsed = status.SpentDayUsd + status.ReservedDayUsd;
        var monthlyPercent = monthlyUsed / status.MonthlyLimitUsd * 100m;
        var dailyPercent = dailyUsed / status.DailyLimitUsd * 100m;
        var data = new Dictionary<string, object>
        {
            ["monthlyUsedUsd"] = monthlyUsed,
            ["monthlyLimitUsd"] = status.MonthlyLimitUsd,
            ["monthlyPercent"] = decimal.Round(monthlyPercent, 2),
            ["dailyUsedUsd"] = dailyUsed,
            ["dailyLimitUsd"] = status.DailyLimitUsd,
            ["dailyPercent"] = decimal.Round(dailyPercent, 2)
        };

        if (monthlyPercent >= 100m || dailyPercent >= 100m)
        {
            return HealthCheckResult.Unhealthy("Research budget is exhausted.", data: data);
        }

        if (monthlyPercent >= 80m || dailyPercent >= 80m)
        {
            return HealthCheckResult.Degraded("Research budget is at least 80% used.", data: data);
        }
        return HealthCheckResult.Healthy("Research budget is available.", data);
    }
}
