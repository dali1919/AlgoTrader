using System.Text.Json;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using AlgoTrader.Trading;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace AlgoTrader.IntegrationTests;

public sealed class OrderStoragePortTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task InsertOrderIntentAsync_DuplicateAndRestart_PreservesOneOrderAndMatchingOutboxEvent(bool emptyIdentity)
    {
        await using var database = SqliteTestDatabase.Create(nameof(OrderStoragePortTests));
        var factory = CreateFactory(database.ConnectionString);
        await new SqliteTradingStoreInitializer(factory).InitializeAsync(CancellationToken.None);
        IOrderStore store = new EfTradingRepository(factory);
        var order = new TradingOrder
        {
            Id = emptyIdentity ? Guid.Empty : Guid.NewGuid(), ClientOrderId = "client-1", Symbol = "SPY", Quantity = 1.125m,
            LimitPrice = 523.45m, Side = "Buy", Status = "Pending", CreatedUtc = DateTime.UtcNow.AddMinutes(-1)
        };

        Assert.That(await store.InsertOrderIntentAsync(order, CancellationToken.None), Is.True);
        Assert.That(await store.InsertOrderIntentAsync(order with { Id = Guid.NewGuid() }, CancellationToken.None), Is.False);

        IOrderStore restarted = new EfTradingRepository(CreateFactory(database.ConnectionString));
        var stored = (await restarted.RecentOrdersAsync(50, CancellationToken.None)).Single();
        Assert.That(stored.Id, Is.Not.EqualTo(Guid.Empty));
        Assert.That(stored, Is.EqualTo(order with { Id = stored.Id }));
        await using var db = await factory.CreateDbContextAsync();
        var outbox = await db.Outbox.AsNoTracking().SingleAsync();
        Assert.Multiple(() =>
        {
            Assert.That(outbox.EventType, Is.EqualTo("OrderIntentCreated"));
            Assert.That(JsonSerializer.Deserialize<TradingOrder>(outbox.JsonPayload), Is.EqualTo(stored));
            Assert.That(outbox.ProcessedUtc, Is.Null);
            Assert.That(outbox.Attempts, Is.Zero);
        });
    }

    [Test]
    public async Task InsertOrderIntentAsync_OutboxWriteFails_RollsBackOrderAndAllowsRetry()
    {
        await using var database = SqliteTestDatabase.Create(nameof(OrderStoragePortTests));
        var factory = CreateFactory(database.ConnectionString);
        await new SqliteTradingStoreInitializer(factory).InitializeAsync(CancellationToken.None);
        await using var db = await factory.CreateDbContextAsync();
        await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER reject_outbox BEFORE INSERT ON Outbox BEGIN SELECT RAISE(ABORT, 'fixture outbox failure'); END");
        IOrderStore store = new EfTradingRepository(factory);
        var order = new TradingOrder { ClientOrderId = "retry", Symbol = "SPY", Quantity = 2, Side = "Buy" };

        Assert.That(await store.InsertOrderIntentAsync(order, CancellationToken.None), Is.False);

        Assert.That(await db.Orders.CountAsync(), Is.Zero);
        Assert.That(await db.Outbox.CountAsync(), Is.Zero);
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_outbox");
        Assert.That(await store.InsertOrderIntentAsync(order, CancellationToken.None), Is.True);
        Assert.That(await db.Orders.CountAsync(), Is.EqualTo(1));
        Assert.That(await db.Outbox.CountAsync(), Is.EqualTo(1));
    }

    [TestCase("", "SPY", 1)]
    [TestCase("client", " ", 1)]
    [TestCase("client", "SPY", 0)]
    [TestCase("client", "SPY", -1)]
    public async Task InsertOrderIntentAsync_InvalidIntent_RejectsWithoutOrderOrEvent(string client, string symbol, decimal quantity)
    {
        await using var database = SqliteTestDatabase.Create(nameof(OrderStoragePortTests));
        var factory = CreateFactory(database.ConnectionString);
        await new SqliteTradingStoreInitializer(factory).InitializeAsync(CancellationToken.None);
        IOrderStore store = new EfTradingRepository(factory);

        Assert.ThrowsAsync<ArgumentException>(() => store.InsertOrderIntentAsync(
            new TradingOrder { ClientOrderId = client, Symbol = symbol, Quantity = quantity }, CancellationToken.None));

        await using var db = await factory.CreateDbContextAsync();
        Assert.That(await db.Orders.CountAsync(), Is.Zero);
        Assert.That(await db.Outbox.CountAsync(), Is.Zero);
    }

    [Test]
    public async Task InsertOrderIntentAsync_Canceled_DoesNotPersistOrderOrEvent()
    {
        await using var database = SqliteTestDatabase.Create(nameof(OrderStoragePortTests));
        var factory = CreateFactory(database.ConnectionString);
        await new SqliteTradingStoreInitializer(factory).InitializeAsync(CancellationToken.None);
        IOrderStore store = new EfTradingRepository(factory);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.CatchAsync<OperationCanceledException>(() => store.InsertOrderIntentAsync(
            new TradingOrder { ClientOrderId = "canceled", Symbol = "SPY", Quantity = 1 }, cancellation.Token));

        await using var db = await factory.CreateDbContextAsync();
        Assert.That(await db.Orders.CountAsync(), Is.Zero);
        Assert.That(await db.Outbox.CountAsync(), Is.Zero);
    }

    [Test]
    public async Task RecentOrdersAsync_ExtremeLimits_KeepsDescendingOrderAndOneToFiveHundredBounds()
    {
        await using var database = SqliteTestDatabase.Create(nameof(OrderStoragePortTests));
        var factory = CreateFactory(database.ConnectionString);
        await new SqliteTradingStoreInitializer(factory).InitializeAsync(CancellationToken.None);
        await using var db = await factory.CreateDbContextAsync();
        var start = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        db.Orders.AddRange(Enumerable.Range(0, 501).Select(index => new OrderEntity
        {
            ClientOrderId = index.ToString(), Symbol = "SPY", Quantity = 1, CreatedUtc = start.AddMinutes(index)
        }));
        await db.SaveChangesAsync();
        IOrderStore store = new EfTradingRepository(factory);

        var minimum = await store.RecentOrdersAsync(0, CancellationToken.None);
        var maximum = await store.RecentOrdersAsync(1000, CancellationToken.None);

        Assert.That(minimum.Single().ClientOrderId, Is.EqualTo("500"));
        Assert.That(maximum, Has.Count.EqualTo(500));
        Assert.That(maximum.Select(order => order.CreatedUtc), Is.Ordered.Descending);
        Assert.That(maximum.Last().ClientOrderId, Is.EqualTo("1"));
    }

    private static IDbContextFactory<TradingDbContext> CreateFactory(string connection) =>
        new PooledDbContextFactory<TradingDbContext>(new DbContextOptionsBuilder<TradingDbContext>().UseSqlite(connection).Options);
}
