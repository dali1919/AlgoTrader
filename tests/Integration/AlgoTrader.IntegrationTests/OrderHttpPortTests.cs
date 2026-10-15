using System.Net.Http.Json;
using System.Text.Json;
using AlgoTrader.Host;
using AlgoTrader.Hosting;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using AlgoTrader.Trading;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AlgoTrader.IntegrationTests;

public sealed class OrderHttpPortTests
{
    [Test]
    public async Task StartAsync_InjectedOrderStore_PreservesHttpShapeDefaultsIdempotencyAndRestart()
    {
        await using var database = SqliteTestDatabase.Create($"OrderHttp/{Guid.NewGuid():N}");
        await using var selected = SqliteTestDatabase.Create(nameof(OrderHttpPortTests));
        var factory = new PooledDbContextFactory<TradingDbContext>(new DbContextOptionsBuilder<TradingDbContext>()
            .UseSqlite(selected.ConnectionString).Options);
        var observed = new ObservedOrderStore(new EfTradingRepository(factory));
        Guid id;

        await using (var app = await StartAsync(database.DatabasePath, observed, factory))
        {
            using var client = CreateClient(app);
            var request = new { clientOrderId = "http-order", symbol = "SPY", quantity = 1.25m, side = "Buy" };
            using var created = await client.PostAsJsonAsync("/api/orders/intent", request);
            created.EnsureSuccessStatusCode();
            using var duplicate = await client.PostAsJsonAsync("/api/orders/intent", request);
            duplicate.EnsureSuccessStatusCode();
            var first = await created.Content.ReadFromJsonAsync<JsonElement>();
            var second = await duplicate.Content.ReadFromJsonAsync<JsonElement>();
            var recent = await client.GetFromJsonAsync<JsonElement[]>("/api/orders/recent");
            var order = recent!.Single();
            id = order.GetProperty("id").GetGuid();

            Assert.Multiple(() =>
            {
                Assert.That(first.EnumerateObject().Select(property => property.Name), Is.EqualTo(new[] { "created" }));
                Assert.That(first.GetProperty("created").GetBoolean(), Is.True);
                Assert.That(second.GetProperty("created").GetBoolean(), Is.False);
                Assert.That(order.EnumerateObject().Select(property => property.Name), Is.EquivalentTo(new[]
                {
                    "id", "clientOrderId", "symbol", "quantity", "limitPrice", "side", "status", "createdUtc"
                }));
                Assert.That(id, Is.Not.EqualTo(Guid.Empty));
                Assert.That(order.GetProperty("status").GetString(), Is.EqualTo("Pending"));
                Assert.That(order.GetProperty("limitPrice").ValueKind, Is.EqualTo(JsonValueKind.Null));
                Assert.That(order.GetProperty("createdUtc").GetDateTime(), Is.GreaterThan(DateTime.UtcNow.AddMinutes(-5)));
                Assert.That(order.GetProperty("quantity").GetDecimal(), Is.EqualTo(1.25m));
                Assert.That(observed.Writes, Is.EqualTo(2));
                Assert.That(observed.Reads, Is.EqualTo(1));
            });
            await using var db = await factory.CreateDbContextAsync();
            Assert.That(await db.Orders.CountAsync(), Is.EqualTo(1));
            Assert.That(await db.Outbox.CountAsync(), Is.EqualTo(1));
            var dispatcher = new OutboxDispatcher(app.Services.GetRequiredService<IServiceScopeFactory>(),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<OutboxDispatcher>.Instance);
            await dispatcher.DispatchOnceAsync(CancellationToken.None);
            Assert.That((await db.Outbox.AsNoTracking().SingleAsync()).ProcessedUtc, Is.Not.Null);
            await app.StopAsync();
        }

        var restartedFactory = new PooledDbContextFactory<TradingDbContext>(new DbContextOptionsBuilder<TradingDbContext>()
            .UseSqlite(selected.ConnectionString).Options);
        var restoredStore = new ObservedOrderStore(new EfTradingRepository(restartedFactory));
        await using var restarted = await StartAsync(database.DatabasePath, restoredStore, restartedFactory);
        using var restartedClient = CreateClient(restarted);
        var restored = await restartedClient.GetFromJsonAsync<TradingOrder[]>("/api/orders/recent?limit=1");
        Assert.That(restored!.Single().Id, Is.EqualTo(id));
        Assert.That(restoredStore.Reads, Is.EqualTo(1));
        await restarted.StopAsync();
    }

    private static async Task<WebApplication> StartAsync(string path, IOrderStore store, IDbContextFactory<TradingDbContext> factory)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = Path.GetDirectoryName(path) });
        builder.Configuration["Research:DatabasePath"] = path;
        builder.Configuration["Research:Enabled"] = "false";
        builder.Configuration["DataHub:Enabled"] = "false";
        builder.Configuration["ALGOTRADER_ADMIN_TOKEN"] = "order-port-test";
        builder.Services.AddSingleton(new BusinessApplicationSelection(BusinessApplication.Trading));
        builder.Services.AddSingleton(store);
        await HostServiceRegistration.RegisterAsync(builder);
        // The SQLite backend's initializer, health check and dispatcher share the same selected owner.
        builder.Services.Replace(ServiceDescriptor.Singleton(factory));
        var app = builder.Build();
        try
        {
            await HostApplicationInitializer.InitializeAsync(app);
            HostApplicationPipeline.Configure(app);
            app.Urls.Add("http://127.0.0.1:0");
            await app.StartAsync();
            return app;
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }

    private static HttpClient CreateClient(WebApplication app)
    {
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        var client = new HttpClient { BaseAddress = new Uri(address) };
        client.DefaultRequestHeaders.Add("X-Admin-Token", "order-port-test");
        return client;
    }
}
