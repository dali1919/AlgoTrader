using AlgoTrader.Host;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using AlgoTrader.Trading;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace AlgoTrader.IntegrationTests;

public sealed class TradingBackendTests
{
    [Test]
    public async Task InitializeAsync_SelectedBackend_OrdersDispatchAndReadinessShareOwner()
    {
        await using var database = SqliteTestDatabase.Create($"Backend/{Guid.NewGuid():N}");
        await using var selected = SqliteTestDatabase.Create(nameof(TradingBackendTests));
        var factory = Factory(selected.ConnectionString);
        ITradingPersistence backend = new SqliteTradingPersistence(factory);
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["Research:DatabasePath"] = database.DatabasePath;
        builder.Services.AddSingleton(backend);
        await HostServiceRegistration.RegisterAsync(builder);
        await using var app = builder.Build();
        await HostApplicationInitializer.InitializeAsync(app);

        Assert.That(app.Services.GetRequiredService<IOrderStore>(), Is.SameAs(backend.Orders));
        Assert.That(app.Services.GetRequiredService<ITradingStoreInitializer>(), Is.SameAs(backend.Initializer));
        Assert.That(app.Services.GetRequiredService<IOrderOutboxStore>(), Is.SameAs(backend.Outbox));
        Assert.That(await backend.Orders.InsertOrderIntentAsync(new TradingOrder { ClientOrderId = "selected", Symbol = "SPY", Quantity = 1 }, CancellationToken.None), Is.True);
        Assert.That(await backend.Outbox.ReadPendingAsync(50, CancellationToken.None), Has.Count.EqualTo(1));
        using var dispatcher = ActivatorUtilities.CreateInstance<OutboxDispatcher>(app.Services);
        Assert.That(await dispatcher.DispatchOnceAsync(CancellationToken.None), Is.EqualTo(1));
        Assert.That(await backend.Outbox.ReadPendingAsync(50, CancellationToken.None), Is.Empty);
        var report = await app.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync(check => check.Name == "trading-database");
        Assert.That(report.Status, Is.EqualTo(HealthStatus.Healthy));
        await using var legacy = new SqliteConnection($"Data Source={Path.Combine(Path.GetDirectoryName(database.DatabasePath)!, "algtrader-industrial.db")}");
        await legacy.OpenAsync();
        await using var command = legacy.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE name='Orders'";
        Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.Zero);
    }

    [Test]
    public async Task AcknowledgeAsync_FailingBatch_RollsBackAndRetryIsIdempotent()
    {
        await using var database = SqliteTestDatabase.Create(nameof(TradingBackendTests));
        var factory = Factory(database.ConnectionString);
        ITradingPersistence backend = new SqliteTradingPersistence(factory);
        await backend.Initializer.InitializeAsync(CancellationToken.None);
        await using var db = await factory.CreateDbContextAsync();
        db.Outbox.AddRange(new OutboxEntity { JsonPayload = "ok", CreatedUtc = DateTime.UtcNow.AddMinutes(-2) },
            new OutboxEntity { JsonPayload = "fail", CreatedUtc = DateTime.UtcNow.AddMinutes(-1) },
            new OutboxEntity { JsonPayload = "exhausted", Attempts = 10 });
        await db.SaveChangesAsync();
        var pending = await backend.Outbox.ReadPendingAsync(50, CancellationToken.None);
        Assert.That(pending.Select(item => item.JsonPayload), Is.EqualTo(new[] { "ok", "fail" }));
        Assert.That(await backend.Outbox.ReadPendingAsync(1, CancellationToken.None), Has.Count.EqualTo(1));
        var ids = pending.Select(item => item.Id).ToArray();
        await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER fail_ack BEFORE UPDATE ON Outbox WHEN NEW.JsonPayload='fail' BEGIN SELECT RAISE(ABORT, 'fixture'); END");

        Assert.ThrowsAsync<DbUpdateException>(() => backend.Outbox.AcknowledgeAsync(ids, DateTime.UtcNow, CancellationToken.None));

        Assert.That(await db.Outbox.AsNoTracking().CountAsync(item => item.ProcessedUtc != null), Is.Zero);
        Assert.That(await db.Outbox.AsNoTracking().CountAsync(item => item.Attempts == 0), Is.EqualTo(2));
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER fail_ack");
        await backend.Outbox.AcknowledgeAsync(ids, DateTime.UtcNow, CancellationToken.None);
        await backend.Outbox.AcknowledgeAsync(ids, DateTime.UtcNow, CancellationToken.None);
        await backend.Outbox.AcknowledgeAsync([], DateTime.UtcNow, CancellationToken.None);
        Assert.That(await db.Outbox.AsNoTracking().CountAsync(item => item.Attempts == 1 && item.ProcessedUtc != null), Is.EqualTo(2));
        Assert.That(await backend.Outbox.ReadPendingAsync(50, CancellationToken.None), Is.Empty);
        Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => backend.Outbox.ReadPendingAsync(0, CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => backend.Outbox.AcknowledgeAsync([Guid.Empty], DateTime.UtcNow, CancellationToken.None));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.CatchAsync<OperationCanceledException>(() => backend.Outbox.AcknowledgeAsync(ids, DateTime.UtcNow, canceled.Token));
    }

    [Test]
    public async Task CheckHealthAsync_UnavailableSelectedStore_IsUnhealthy()
    {
        await using var database = SqliteTestDatabase.Create(nameof(TradingBackendTests));
        var backend = new SqliteTradingPersistence(Factory($"Data Source={database.DatabasePath};Mode=ReadOnly"));
        var report = await new TradingDbHealthCheck(backend).CheckHealthAsync(new HealthCheckContext());
        Assert.That(report.Status, Is.EqualTo(HealthStatus.Unhealthy));
    }

    private static IDbContextFactory<TradingDbContext> Factory(string connection) =>
        new PooledDbContextFactory<TradingDbContext>(new DbContextOptionsBuilder<TradingDbContext>().UseSqlite(connection).Options);
}
