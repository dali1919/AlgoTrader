using System.Net.Http.Json;
using AlgoTrader.Application;
using AlgoTrader.Host;
using AlgoTrader.Host.Controllers;
using AlgoTrader.Hosting;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace AlgoTrader.IntegrationTests;

public sealed class OperationalControllerPortTests
{
    [TestCase(typeof(OrdersController))]
    [TestCase(typeof(SystemController))]
    [TestCase(typeof(SourcesController))]
    public void Controller_StorageDependenciesAndHttpInputs_DoNotExposeProviderTypes(Type controller)
    {
        var types = controller.GetConstructors().SelectMany(constructor => constructor.GetParameters())
            .Concat(controller.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.DeclaredOnly).SelectMany(method => method.GetParameters()))
            .Select(parameter => parameter.ParameterType);

        Assert.That(types.Select(type => type.Assembly.GetName().Name), Has.None.Contains(".Sqlite"));
    }

    [Test]
    public async Task StartAsync_InjectedQuota_ReportsSelectedUsageAcrossHttpAndRestart()
    {
        await using var database = SqliteTestDatabase.Create($"QuotaHttp/{Guid.NewGuid():N}");
        await using var selected = SqliteTestDatabase.Create(nameof(OperationalControllerPortTests));
        var quota = new MonthlyDocumentQuota(selected.ConnectionString, new DocumentFilterOptions());
        await quota.InitializeAsync(CancellationToken.None);
        Assert.That(await quota.TryReserveAsync(CancellationToken.None), Is.True);
        Assert.That(await quota.TryReserveAsync(CancellationToken.None), Is.True);

        await using (var app = await StartAsync(database.DatabasePath, quota))
        {
            using var client = CreateClient(app);
            var limits = await client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/config/limits");

            Assert.That(limits.GetProperty("usedThisMonth").GetInt32(), Is.EqualTo(2));
            Assert.That(limits.GetProperty("monthlyDocumentLimit").GetInt32(), Is.EqualTo(new DocumentFilterOptions().MaximumDocumentsPerMonth));
            Assert.That(await app.Services.GetRequiredService<IMonthlyDocumentQuota>().TryReserveAsync(CancellationToken.None), Is.True);
            await app.StopAsync();
        }

        await using var restarted = await StartAsync(database.DatabasePath,
            new MonthlyDocumentQuota(selected.ConnectionString, new DocumentFilterOptions()));
        using var restartedClient = CreateClient(restarted);
        var restored = await restartedClient.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/config/limits");
        Assert.That(restored.GetProperty("usedThisMonth").GetInt32(), Is.EqualTo(3));
        await restarted.StopAsync();
    }

    private static async Task<WebApplication> StartAsync(string path, IMonthlyDocumentQuota quota)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = Path.GetDirectoryName(path) });
        builder.Configuration["Research:DatabasePath"] = path;
        builder.Configuration["Research:Enabled"] = "false";
        builder.Configuration["DataHub:Enabled"] = "false";
        builder.Configuration["ALGOTRADER_ADMIN_TOKEN"] = "quota-port-test";
        builder.Services.AddSingleton(new BusinessApplicationSelection(BusinessApplication.Data));
        builder.Services.AddSingleton(quota);
        await HostServiceRegistration.RegisterAsync(builder);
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
        client.DefaultRequestHeaders.Add("X-Admin-Token", "quota-port-test");
        return client;
    }
}
