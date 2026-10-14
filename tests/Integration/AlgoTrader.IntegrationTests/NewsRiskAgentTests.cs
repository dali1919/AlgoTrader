using AlgoTrader.Application;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;

namespace AlgoTrader.IntegrationTests;

public sealed class NewsRiskAgentTests
{
    [Test]
    public async Task TryClaimAsync_ConcurrentWorkers_OnlyOneOwnerAndImmutableCachedOutput()
    {
        await using var database = SqliteTestDatabase.Create(nameof(NewsRiskAgentTests));
        var cache = new SqliteNewsModelCache(database.ConnectionString);
        await cache.InitializeAsync(CancellationToken.None);
        var key = new string('A', 64);

        var claims = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => new SqliteNewsModelCache(database.ConnectionString).TryClaimAsync(key, CancellationToken.None)));

        Assert.That(claims.Count(x => x), Is.EqualTo(1));
        await cache.CompleteAsync(key, "{\"findings\":[]}", CancellationToken.None);
        Assert.That(await new SqliteNewsModelCache(database.ConnectionString).ReadAsync(key, CancellationToken.None), Is.EqualTo("{\"findings\":[]}"));
        await cache.CompleteAsync(key, "{\"findings\":[]}", CancellationToken.None);
        Assert.ThrowsAsync<InvalidOperationException>(() => cache.CompleteAsync(key, "{\"findings\":[1]}", CancellationToken.None));
        Assert.ThrowsAsync<InvalidOperationException>(() => cache.FailAsync(key, "downstream-failed", CancellationToken.None));
    }

    [Test]
    public async Task TryReserveAsync_SharedQuotaAndFailedModelClaim_SpentReservationSurvivesRestart()
    {
        await using var database = SqliteTestDatabase.Create(nameof(NewsRiskAgentTests));
        var options = new DocumentFilterOptions { MaximumDocumentsPerMonth = 2 };
        var quota = new MonthlyDocumentQuota(database.ConnectionString, options);
        await quota.InitializeAsync(CancellationToken.None);
        var cache = new SqliteNewsModelCache(database.ConnectionString);
        await cache.InitializeAsync(CancellationToken.None);
        var key = new string('B', 64);
        Assert.That(await cache.TryClaimAsync(key, CancellationToken.None), Is.True);
        Assert.That(await quota.TryReserveAsync(CancellationToken.None), Is.True);

        await cache.FailAsync(key, "malformed-model-output", CancellationToken.None);
        var reservations = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => new MonthlyDocumentQuota(database.ConnectionString, options).TryReserveAsync(CancellationToken.None)));

        Assert.That(reservations.Count(x => x), Is.EqualTo(1));
        Assert.That(await new MonthlyDocumentQuota(database.ConnectionString, options).GetUsedAsync(CancellationToken.None), Is.EqualTo(2));
        Assert.That(await cache.TryClaimAsync(key, CancellationToken.None), Is.False);
        Assert.That(await cache.ReadAsync(key, CancellationToken.None), Is.Null);
    }
}
