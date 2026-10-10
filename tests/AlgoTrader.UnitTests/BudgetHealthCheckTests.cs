using AlgoTrader.Application;
using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Moq;

namespace AlgoTrader.UnitTests;

public sealed class BudgetHealthCheckTests
{
    [TestCase(5, 10, HealthStatus.Healthy)]
    [TestCase(8, 10, HealthStatus.Degraded)]
    [TestCase(10, 10, HealthStatus.Unhealthy)]
    public async Task CheckHealthAsync_UsesSpentAndReservedBudget(decimal used, decimal limit, HealthStatus expected)
    {
        var guard = new Mock<IBudgetGuard>();
        guard.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BudgetStatus(limit, limit, 0, used, 0, 0));
        var check = new BudgetHealthCheck(guard.Object);

        var result = await check.CheckHealthAsync(Context(), CancellationToken.None);

        Assert.That(result.Status, Is.EqualTo(expected));
        Assert.That(result.Data["monthlyUsedUsd"], Is.EqualTo(used));
    }

    [Test]
    public async Task CheckHealthAsync_InvalidLimit_ReturnsUnhealthy()
    {
        var guard = new Mock<IBudgetGuard>();
        guard.Setup(x => x.GetStatusAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BudgetStatus(0, 1, 0, 0, 0, 0));
        var result = await new BudgetHealthCheck(guard.Object).CheckHealthAsync(Context(), CancellationToken.None);
        Assert.That(result.Status, Is.EqualTo(HealthStatus.Unhealthy));
    }

    private static HealthCheckContext Context() => new()
    {
        Registration = new HealthCheckRegistration("budget", Mock.Of<IHealthCheck>(), HealthStatus.Unhealthy, tags: null)
    };
}